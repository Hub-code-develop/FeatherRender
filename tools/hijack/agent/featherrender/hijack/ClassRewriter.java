// SPDX-License-Identifier: MIT
package featherrender.hijack;

import java.io.ByteArrayInputStream;
import java.io.ByteArrayOutputStream;
import java.io.DataInputStream;
import java.io.DataOutputStream;
import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.HashMap;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import java.util.Set;

/**
 * 极简 class 文件重写器：不碰任何方法字节码，只改常量池里的“归属类”。
 * <p>
 * 对每个 CONSTANT_Methodref / InterfaceMethodref / Fieldref：
 * 如果它指向的类以 <code>ownerPrefix</code> 开头（如 <code>org/lwjgl/opengl/GL</code>），
 * 并且“方法名 + 描述符”在桥（{@link GLBridge}）里存在同名同签名的方法，
 * 就给这条引用换一个 CONSTANT_Class —— 指向桥类。找不到同签名方法的引用原样保留（fail-open，
 * 继续走原来的库），所以只重写确定能接住的调用。
 * <p>
 * 做法：在常量池末尾追加 1 个 Utf8（桥的内部名）+ 每个被改写的原归属类各追加 1 个 Class，
 * 再重写受影响引用项的 class_index；其余字节（字节码、属性、异常表……）原样照抄。
 */
final class ClassRewriter
{
    private ClassRewriter() { }

    static final class Result
    {
        final byte[] bytes;
        final int redirected;
        final List<String> owners;

        Result(byte[] bytes, int redirected, List<String> owners)
        {
            this.bytes = bytes;
            this.redirected = redirected;
            this.owners = owners;
        }
    }

    private static final int TAG_UTF8 = 1, TAG_CLASS = 7, TAG_FIELDREF = 9, TAG_METHODREF = 10,
        TAG_INTERFACE_METHODREF = 11, TAG_NAME_AND_TYPE = 12;

    static Result rewrite(byte[] classBytes, String ownerPrefix, String bridgeInternal, Set<String> supported) throws IOException
    {
        DataInputStream in = new DataInputStream(new ByteArrayInputStream(classBytes));
        if (in.readInt() != 0xCAFEBABE) return null;
        int minor = in.readUnsignedShort();
        int major = in.readUnsignedShort();
        int cpCount = in.readUnsignedShort();

        int[] tag = new int[cpCount];
        byte[][] raw = new byte[cpCount][];
        String[] utf8 = new String[cpCount];
        int[] classNameIdx = new int[cpCount];
        int[] refClass = new int[cpCount];
        int[] refNat = new int[cpCount];
        int[] natName = new int[cpCount];
        int[] natDesc = new int[cpCount];

        for (int i = 1; i < cpCount; i++)
        {
            int t = in.readUnsignedByte();
            tag[i] = t;
            switch (t)
            {
                case TAG_UTF8 ->
                {
                    int len = in.readUnsignedShort();
                    byte[] s = in.readNBytes(len);
                    utf8[i] = new String(s, StandardCharsets.UTF_8);
                    raw[i] = concat(u1(t), u2(len), s);
                }
                case 3, 4 -> raw[i] = concat(u1(t), in.readNBytes(4));
                case 5, 6 ->
                {
                    raw[i] = concat(u1(t), in.readNBytes(8));
                    i++; // long / double 占两个常量池槽
                }
                case TAG_CLASS ->
                {
                    int ni = in.readUnsignedShort();
                    classNameIdx[i] = ni;
                    raw[i] = concat(u1(t), u2(ni));
                }
                case 8, 16, 19, 20 -> raw[i] = concat(u1(t), in.readNBytes(2));
                case TAG_FIELDREF, TAG_METHODREF, TAG_INTERFACE_METHODREF ->
                {
                    int c = in.readUnsignedShort();
                    int n = in.readUnsignedShort();
                    refClass[i] = c;
                    refNat[i] = n;
                    raw[i] = concat(u1(t), u2(c), u2(n));
                }
                case TAG_NAME_AND_TYPE ->
                {
                    int n = in.readUnsignedShort();
                    int d = in.readUnsignedShort();
                    natName[i] = n;
                    natDesc[i] = d;
                    raw[i] = concat(u1(t), u2(n), u2(d));
                }
                case 15 -> raw[i] = concat(u1(t), in.readNBytes(3));
                case 17, 18 -> raw[i] = concat(u1(t), in.readNBytes(4));
                default -> throw new IOException("未知常量池 tag " + t + "（槽 " + i + "）");
            }
        }

        // 1) 找出可接管的引用，并给每个“原归属类”分配一个新的 Class 槽（指向桥）
        int newUtf8Idx = cpCount;
        Map<Integer, Integer> newClassForOwner = new LinkedHashMap<>();
        Map<Integer, Integer> newClassForRef = new HashMap<>();
        List<String> owners = new ArrayList<>();
        for (int i = 1; i < cpCount; i++)
        {
            int t = tag[i];
            if (t != TAG_METHODREF && t != TAG_INTERFACE_METHODREF && t != TAG_FIELDREF) continue;
            int c = refClass[i], nat = refNat[i];
            if (c <= 0 || c >= cpCount || tag[c] != TAG_CLASS) continue;
            if (nat <= 0 || nat >= cpCount || tag[nat] != TAG_NAME_AND_TYPE) continue;
            String owner = utf8[classNameIdx[c]];
            if (owner == null || !owner.startsWith(ownerPrefix)) continue;
            String name = utf8[natName[nat]];
            String desc = utf8[natDesc[nat]];
            if (name == null || desc == null || !supported.contains(name + desc)) continue;

            Integer nc = newClassForOwner.get(c);
            if (nc == null)
            {
                nc = cpCount + 1 + newClassForOwner.size();
                newClassForOwner.put(c, nc);
                owners.add(owner);
            }
            newClassForRef.put(i, nc);
        }
        if (newClassForRef.isEmpty()) return null;

        // 2) 重新序列化：原常量池（仅改写受影响引用项的 class_index）→ 追加 Utf8 + 各新 Class → 原样照抄剩余部分
        ByteArrayOutputStream bos = new ByteArrayOutputStream(classBytes.length + 96);
        DataOutputStream out = new DataOutputStream(bos);
        out.writeInt(0xCAFEBABE);
        out.writeShort(minor);
        out.writeShort(major);
        out.writeShort(cpCount + 1 + newClassForOwner.size());
        for (int i = 1; i < cpCount; i++)
        {
            if (raw[i] == null) continue; // long / double 的占位槽
            Integer nc = newClassForRef.get(i);
            if (nc != null) out.write(concat(u1(tag[i]), u2(nc), u2(refNat[i])));
            else out.write(raw[i]);
        }
        byte[] bridgeBytes = bridgeInternal.getBytes(StandardCharsets.UTF_8);
        out.write(concat(u1(TAG_UTF8), u2(bridgeBytes.length), bridgeBytes));
        for (int k = 0; k < newClassForOwner.size(); k++)
            out.write(concat(u1(TAG_CLASS), u2(newUtf8Idx)));
        out.write(in.readAllBytes()); // access_flags 之后的全部内容原样保留
        out.flush();
        return new Result(bos.toByteArray(), newClassForRef.size(), owners);
    }

    private static byte[] u1(int v) { return new byte[] { (byte) v }; }

    private static byte[] u2(int v) { return new byte[] { (byte) (v >>> 8), (byte) v }; }

    private static byte[] concat(byte[]... parts)
    {
        int n = 0;
        for (byte[] p : parts) n += p.length;
        byte[] r = new byte[n];
        int off = 0;
        for (byte[] p : parts)
        {
            System.arraycopy(p, 0, r, off, p.length);
            off += p.length;
        }
        return r;
    }
}
