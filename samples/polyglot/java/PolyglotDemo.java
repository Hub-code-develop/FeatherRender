// SPDX-License-Identifier: MIT
// 纯 Java 调用者：不经过 LWJGL、不写一行 JNI，直接用 JDK 21 的 Foreign Function & Memory API
// 加载 FeatherRender 的 libGL，画三角形并校验像素，再验证 fr_gl_disguise 伪装档案。
//
// 编译： javac --enable-preview --release 21 -d out samples/polyglot/java/PolyglotDemo.java
// 运行： java --enable-preview -cp out PolyglotDemo <libGL.dylib>

import java.lang.foreign.*;
import java.lang.invoke.MethodHandle;
import java.nio.file.Path;

public class PolyglotDemo {
    static final int W = 320, H = 240;

    static final int GL_DEPTH_BUFFER_BIT = 0x0100, GL_COLOR_BUFFER_BIT = 0x4000, GL_DEPTH_TEST = 0x0B71;
    static final int GL_VERTEX_SHADER = 0x8B31, GL_FRAGMENT_SHADER = 0x8B30;
    static final int GL_COMPILE_STATUS = 0x8B81, GL_LINK_STATUS = 0x8B82;
    static final int GL_ARRAY_BUFFER = 0x8892, GL_STATIC_DRAW = 0x88E4, GL_FLOAT = 0x1406, GL_TRIANGLES = 0x0004;
    static final int GL_RGBA = 0x1908, GL_UNSIGNED_BYTE = 0x1401;
    static final int GL_VENDOR = 0x1F00, GL_RENDERER = 0x1F01, GL_VERSION = 0x1F02, GL_EXTENSIONS = 0x1F03;
    static final int GL_MAJOR_VERSION = 0x821B, GL_MINOR_VERSION = 0x821C, GL_NUM_EXTENSIONS = 0x821D;
    static final int GL_CONTEXT_PROFILE_MASK = 0x9126;

    static final ValueLayout.OfInt I = ValueLayout.JAVA_INT;
    static final ValueLayout.OfLong J = ValueLayout.JAVA_LONG;
    static final ValueLayout.OfFloat F = ValueLayout.JAVA_FLOAT;
    static final ValueLayout.OfDouble D = ValueLayout.JAVA_DOUBLE;
    static final ValueLayout.OfByte B = ValueLayout.JAVA_BYTE;
    static final AddressLayout P = ValueLayout.ADDRESS;

    static Linker linker;
    static SymbolLookup lookup;
    static Arena arena;
    static int failures = 0;

    static MethodHandle fn(String name, FunctionDescriptor fd) {
        return linker.downcallHandle(
            lookup.find(name).orElseThrow(() -> new IllegalArgumentException("libGL 缺少符号：" + name)), fd);
    }

    static String text(MethodHandle h, Object... args) throws Throwable {
        MemorySegment p = (MemorySegment) h.invokeWithArguments(args);
        return p.reinterpret(Long.MAX_VALUE).getUtf8String(0);
    }

    static void check(String label, boolean ok) {
        System.out.println((ok ? "[通过] " : "[失败] ") + label);
        if (!ok) failures++;
    }

    static int getInt(MethodHandle getIntegerv, int pname) throws Throwable {
        MemorySegment out = arena.allocate(I);
        getIntegerv.invokeWithArguments(pname, out);
        return out.get(I, 0);
    }

    public static void main(String[] args) throws Throwable {
        String lib = args.length > 0 ? args[0] : System.getenv("FR_LIB");
        if (lib == null || lib.isEmpty()) {
            System.err.println("用法: java --enable-preview -cp <classes> PolyglotDemo <libGL.dylib>");
            System.exit(2);
        }
        linker = Linker.nativeLinker();
        lookup = SymbolLookup.libraryLookup(Path.of(lib), Arena.global());
        try (Arena a = Arena.ofConfined()) {
            arena = a;

            var frInit = fn("fr_gl_initialize", FunctionDescriptor.ofVoid(I, I));
            var frDisguise = fn("fr_gl_disguise", FunctionDescriptor.of(I, P));
            var frPersona = fn("fr_gl_persona", FunctionDescriptor.of(P));
            var frReport = fn("fr_gl_stub_report", FunctionDescriptor.of(I, P, I));
            var glGetString = fn("glGetString", FunctionDescriptor.of(P, I));
            var glGetStringi = fn("glGetStringi", FunctionDescriptor.of(P, I, I));
            var glGetError = fn("glGetError", FunctionDescriptor.of(I));
            var glViewport = fn("glViewport", FunctionDescriptor.ofVoid(I, I, I, I));
            var glEnable = fn("glEnable", FunctionDescriptor.ofVoid(I));
            var glClearColor = fn("glClearColor", FunctionDescriptor.ofVoid(F, F, F, F));
            var glClearDepth = fn("glClearDepth", FunctionDescriptor.ofVoid(D));
            var glClear = fn("glClear", FunctionDescriptor.ofVoid(I));
            var glCreateShader = fn("glCreateShader", FunctionDescriptor.of(I, I));
            var glShaderSource = fn("glShaderSource", FunctionDescriptor.ofVoid(I, I, P, P));
            var glCompileShader = fn("glCompileShader", FunctionDescriptor.ofVoid(I));
            var glGetShaderiv = fn("glGetShaderiv", FunctionDescriptor.ofVoid(I, I, P));
            var glCreateProgram = fn("glCreateProgram", FunctionDescriptor.of(I));
            var glAttachShader = fn("glAttachShader", FunctionDescriptor.ofVoid(I, I));
            var glLinkProgram = fn("glLinkProgram", FunctionDescriptor.ofVoid(I));
            var glGetProgramiv = fn("glGetProgramiv", FunctionDescriptor.ofVoid(I, I, P));
            var glUseProgram = fn("glUseProgram", FunctionDescriptor.ofVoid(I));
            var glGetUniformLocation = fn("glGetUniformLocation", FunctionDescriptor.of(I, I, P));
            var glUniform4f = fn("glUniform4f", FunctionDescriptor.ofVoid(I, F, F, F, F));
            var glGenVertexArrays = fn("glGenVertexArrays", FunctionDescriptor.ofVoid(I, P));
            var glBindVertexArray = fn("glBindVertexArray", FunctionDescriptor.ofVoid(I));
            var glGenBuffers = fn("glGenBuffers", FunctionDescriptor.ofVoid(I, P));
            var glBindBuffer = fn("glBindBuffer", FunctionDescriptor.ofVoid(I, I));
            var glBufferData = fn("glBufferData", FunctionDescriptor.ofVoid(I, J, P, I));
            var glEnableVertexAttribArray = fn("glEnableVertexAttribArray", FunctionDescriptor.ofVoid(I));
            var glVertexAttribPointer = fn("glVertexAttribPointer", FunctionDescriptor.ofVoid(I, I, I, B, I, P));
            var glDrawArrays = fn("glDrawArrays", FunctionDescriptor.ofVoid(I, I, I));
            var glFinish = fn("glFinish", FunctionDescriptor.ofVoid());
            var glReadPixels = fn("glReadPixels", FunctionDescriptor.ofVoid(I, I, I, I, I, I, P));
            var glGetIntegerv = fn("glGetIntegerv", FunctionDescriptor.ofVoid(I, P));

            // ---------------- 1. 只用标准 GL 入口画三角形
            frInit.invokeWithArguments(W, H);
            System.out.println("GL_VENDOR   : " + text(glGetString, GL_VENDOR));
            System.out.println("GL_RENDERER : " + text(glGetString, GL_RENDERER));
            System.out.println("GL_VERSION  : " + text(glGetString, GL_VERSION));

            glViewport.invokeWithArguments(0, 0, W, H);
            glEnable.invokeWithArguments(GL_DEPTH_TEST);
            glClearColor.invokeWithArguments(0.10f, 0.16f, 0.22f, 1.0f);
            glClearDepth.invokeWithArguments(1.0d);
            glClear.invokeWithArguments(GL_COLOR_BUFFER_BIT | GL_DEPTH_BUFFER_BIT);

            String[] src = {
                "#version 330 core\nlayout(location = 0) in vec2 aPos;\nvoid main() { gl_Position = vec4(aPos, 0.0, 1.0); }\n",
                "#version 330 core\nuniform vec4 uColor;\nout vec4 fragColor;\nvoid main() { fragColor = uColor; }\n"
            };
            int[] shaders = new int[2];
            int[] kinds = { GL_VERTEX_SHADER, GL_FRAGMENT_SHADER };
            MemorySegment ivOut = arena.allocate(I);
            for (int i = 0; i < 2; i++) {
                shaders[i] = (int) glCreateShader.invokeWithArguments(kinds[i]);
                MemorySegment one = arena.allocate(8L, 8L); // JDK 21：一个指针槽（char* 数组）
                one.setAtIndex(P, 0, arena.allocateUtf8String(src[i]));
                glShaderSource.invokeWithArguments(shaders[i], 1, one, MemorySegment.NULL);
                glCompileShader.invokeWithArguments(shaders[i]);
                glGetShaderiv.invokeWithArguments(shaders[i], GL_COMPILE_STATUS, ivOut);
                if (ivOut.get(I, 0) == 0) throw new IllegalStateException("着色器编译失败");
            }
            int prog = (int) glCreateProgram.invokeWithArguments();
            glAttachShader.invokeWithArguments(prog, shaders[0]);
            glAttachShader.invokeWithArguments(prog, shaders[1]);
            glLinkProgram.invokeWithArguments(prog);
            glGetProgramiv.invokeWithArguments(prog, GL_LINK_STATUS, ivOut);
            if (ivOut.get(I, 0) == 0) throw new IllegalStateException("程序链接失败");
            glUseProgram.invokeWithArguments(prog);
            int colorLoc = (int) glGetUniformLocation.invokeWithArguments(prog, arena.allocateUtf8String("uColor"));
            glUniform4f.invokeWithArguments(colorLoc, 0.90f, 0.35f, 0.85f, 1.0f);

            float[] tri = { -1.0f, -1.0f, -0.1f, -1.0f, -0.55f, 0.9f };
            MemorySegment triSeg = arena.allocate((long) tri.length * 4);
            for (int i = 0; i < tri.length; i++) triSeg.setAtIndex(F, i, tri[i]);

            MemorySegment idOut = arena.allocate(I);
            glGenVertexArrays.invokeWithArguments(1, idOut);
            int vao = idOut.get(I, 0);
            glBindVertexArray.invokeWithArguments(vao);
            glGenBuffers.invokeWithArguments(1, idOut);
            int vbo = idOut.get(I, 0);
            glBindBuffer.invokeWithArguments(GL_ARRAY_BUFFER, vbo);
            glBufferData.invokeWithArguments(GL_ARRAY_BUFFER, (long) tri.length * 4, triSeg, GL_STATIC_DRAW);
            glEnableVertexAttribArray.invokeWithArguments(0);
            glVertexAttribPointer.invokeWithArguments(0, 2, GL_FLOAT, (byte) 0, 8, MemorySegment.NULL);
            glDrawArrays.invokeWithArguments(GL_TRIANGLES, 0, 3);
            glFinish.invokeWithArguments();

            MemorySegment px = arena.allocate((long) W * H * 4);
            glReadPixels.invokeWithArguments(0, 0, W, H, GL_RGBA, GL_UNSIGNED_BYTE, px);
            int err = (int) glGetError.invokeWithArguments();
            byte[] bytes = px.toArray(B);
            int pi = (H / 2 * W + W / 4) * 4;
            int po = (H / 4 * W + W * 3 / 4) * 4;
            System.out.printf("三角形内像素: (%d, %d, %d, %d)  期望 ≈ (230, 89, 217, 255)%n",
                bytes[pi] & 255, bytes[pi + 1] & 255, bytes[pi + 2] & 255, bytes[pi + 3] & 255);
            System.out.printf("清屏区像素  : (%d, %d, %d, %d)  期望 ≈ (26, 41, 56, 255)%n",
                bytes[po] & 255, bytes[po + 1] & 255, bytes[po + 2] & 255, bytes[po + 3] & 255);
            boolean pxOk = err == 0
                && Math.abs((bytes[pi] & 255) - 230) <= 1 && Math.abs((bytes[pi + 1] & 255) - 89) <= 1 && Math.abs((bytes[pi + 2] & 255) - 217) <= 1
                && Math.abs((bytes[po] & 255) - 26) <= 1 && Math.abs((bytes[po + 1] & 255) - 41) <= 1 && Math.abs((bytes[po + 2] & 255) - 56) <= 1;
            check("Java (FFM) 调用者拿到了 FeatherRender 渲染的像素", pxOk);

            // ---------------- 2. 伪装档案
            System.out.println("默认伪装档案: " + text(frPersona));
            int rc = (int) frDisguise.invokeWithArguments(arena.allocateUtf8String("opengl-4.6"));
            String ver = text(glGetString, GL_VERSION);
            int maj = getInt(glGetIntegerv, GL_MAJOR_VERSION), mnr = getInt(glGetIntegerv, GL_MINOR_VERSION);
            int nexts = getInt(glGetIntegerv, GL_NUM_EXTENSIONS), mask = getInt(glGetIntegerv, GL_CONTEXT_PROFILE_MASK);
            String ext0 = text(glGetStringi, GL_EXTENSIONS, 0);
            System.out.println("伪装后档案  : " + text(frPersona));
            System.out.printf("GL_VERSION  : %s / %d.%d (mask=%d, 扩展 %d 个, [0]=%s)%n", ver, maj, mnr, mask, nexts, ext0);
            check("fr_gl_disguise(\"opengl-4.6\") 在 Java 侧同样生效",
                rc == 0 && ver.contains("4.6.0") && maj == 4 && mnr == 6 && mask == 1 && nexts == 4 && "GL_KHR_debug".equals(ext0));

            String manifest = "vendor = Acme Graphics\nrenderer = Acme SoftGPU 9000\nversion = 4.6.0 Acme\n"
                + "major = 4; minor = 6\nextension = GL_ACME_soft_raster\n";
            rc = (int) frDisguise.invokeWithArguments(arena.allocateUtf8String(manifest));
            check("自定义清单伪装：vendor / renderer 被替换",
                rc == 0 && "Acme Graphics".equals(text(glGetString, GL_VENDOR)) && "Acme SoftGPU 9000".equals(text(glGetString, GL_RENDERER)));
            rc = (int) frDisguise.invokeWithArguments(arena.allocateUtf8String("opengl-4.7"));
            check("未知伪装目标被拒绝", rc != 0);
            rc = (int) frDisguise.invokeWithArguments(arena.allocateUtf8String("featherrender"));
            check("fr_gl_disguise(\"featherrender\") 恢复如实自报 4.5.0",
                rc == 0 && "4.5.0 FeatherRender".equals(text(glGetString, GL_VERSION)));

            // ---------------- 3. 没有任何命令落到 stub
            MemorySegment report = arena.allocate(4096);
            int rn = (int) frReport.invokeWithArguments(report, 4095);
            check("Java 路径上没有任何 GL 命令落到 stub", rn == 0);
        }
        System.out.println((failures == 0 ? "[通过]" : "[失败]") + " Java (FFM) 多语言验证：" + failures + " 项失败");
        System.exit(failures == 0 ? 0 : 1);
    }
}
