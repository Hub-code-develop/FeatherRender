// SPDX-License-Identifier: MIT
package featherrender.hijack;

import java.lang.instrument.ClassFileTransformer;
import java.lang.invoke.MethodType;
import java.lang.reflect.Method;
import java.lang.reflect.Modifier;
import java.nio.charset.StandardCharsets;
import java.security.ProtectionDomain;
import java.util.HashSet;
import java.util.Set;

/**
 * 类加载期转换器：把游戏（或任何 JVM 程序）对 <code>org/lwjgl/opengl/GL*</code> 的方法调用
 * 改道到 {@link GLBridge} —— 不改 jar、不改源码、也不需要游戏真的附带 LWJGL 原生库。
 */
public final class HijackTransformer implements ClassFileTransformer
{
    /** 重定向的归属类前缀（LWJGL 的 GL11C / GL15C / GL20C / GL30C / ARB* … 都在其下）。 */
    static final String OWNER_PREFIX = "org/lwjgl/opengl/GL";
    static final String BRIDGE_INTERNAL = "featherrender/hijack/GLBridge";
    private static final byte[] NEEDLE = OWNER_PREFIX.getBytes(StandardCharsets.US_ASCII);

    private final Set<String> supported = new HashSet<>();
    private final boolean verbose;
    private int totalClasses;
    private int totalSites;

    HijackTransformer(boolean verbose)
    {
        this.verbose = verbose;
        // 桥里“有同名同签名方法”的集合：name + JVM 描述符，如 "glClear(I)V"
        for (Method m : GLBridge.class.getDeclaredMethods())
        {
            if (!Modifier.isNative(m.getModifiers())) continue;
            MethodType mt = MethodType.methodType(m.getReturnType(), m.getParameterTypes());
            supported.add(m.getName() + mt.toMethodDescriptorString());
        }
    }

    int totalClasses() { return totalClasses; }

    int totalSites() { return totalSites; }

    @Override
    public byte[] transform(Module module, ClassLoader loader, String className, Class<?> classBeingRedefined,
                            ProtectionDomain protectionDomain, byte[] classfileBuffer)
    {
        if (classfileBuffer == null || className == null || className.startsWith("featherrender.hijack.")) return null;
        if (!contains(classfileBuffer, NEEDLE)) return null; // 绝大多数类不含 LWJGL 引用，直接放过

        try
        {
            ClassRewriter.Result r = ClassRewriter.rewrite(classfileBuffer, OWNER_PREFIX, BRIDGE_INTERNAL, supported);
            if (r == null) return null;
            totalClasses++;
            totalSites += r.redirected;
            if (verbose)
                System.err.printf("[fr-hijack] 重写 %s：%d 处调用 %s → %s%n",
                    className, r.redirected, r.owners, BRIDGE_INTERNAL.replace('/', '.'));
            return r.bytes;
        }
        catch (Throwable t)
        {
            // 劫持失败绝不能把宿主程序带崩：保持原字节码，继续走原来的渲染库
            System.err.printf("[fr-hijack] 重写 %s 失败，保持原样：%s%n", className, t);
            return null;
        }
    }

    private static boolean contains(byte[] haystack, byte[] needle)
    {
        outer:
        for (int i = 0; i + needle.length <= haystack.length; i++)
        {
            for (int j = 0; j < needle.length; j++)
                if (haystack[i + j] != needle[j]) continue outer;
            return true;
        }
        return false;
    }
}
