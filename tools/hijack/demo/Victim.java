// SPDX-License-Identifier: MIT
import featherrender.hijack.GLBridge;
import org.lwjgl.opengl.GL11C;
import org.lwjgl.opengl.GL15C;
import org.lwjgl.opengl.GL20C;
import org.lwjgl.opengl.GL30C;

/**
 * 被劫持的“游戏”：源码里只有 LWJGL 风格的 org.lwjgl.opengl.GL*C 调用，
 * 没有 FeatherRender 的渲染 API、没有真实 LWJGL 原生库、也不需要重新编译。
 * <p>
 * 直接运行 → 第一个 GL 调用就 UnsatisfiedLinkError（替身类没有实现）。
 * 挂上 -javaagent:fr-hijack-agent.jar 运行 → agent 在类加载期把 GL*C 调用重写为 GLBridge，
 * 所有绘制都由 FeatherRender 完成。
 * （GLBridge.init / alloc* / get* 是桥附带的小工具：真实游戏里对应假 GLFW 建上下文 + LWJGL MemoryStack 的活。）
 */
public final class Victim
{
    static final int W = 320, H = 240;
    static int failures = 0;

    static void check(String label, boolean ok)
    {
        System.out.println((ok ? "[通过] " : "[失败] ") + label);
        if (!ok) failures++;
    }

    public static void main(String[] args)
    {
        GLBridge.init(W, H);
        GL11C.glViewport(0, 0, W, H);
        GL11C.glEnable(0x0B71); // GL_DEPTH_TEST
        GL11C.glClearColor(0.10f, 0.16f, 0.22f, 1.0f);
        GL11C.glClear(0x4000 | 0x0100); // GL_COLOR_BUFFER_BIT | GL_DEPTH_BUFFER_BIT

        String vs = "#version 330 core\nlayout(location = 0) in vec2 aPos;\n"
            + "void main() { gl_Position = vec4(aPos, 0.0, 1.0); }\n";
        String fs = "#version 330 core\nuniform vec4 uColor;\nout vec4 fragColor;\n"
            + "void main() { fragColor = uColor; }\n";
        long vsSrc = GLBridge.allocCStringArray(new String[] { vs });
        long fsSrc = GLBridge.allocCStringArray(new String[] { fs });
        long out = GLBridge.allocBytes(4);

        int v = GL20C.glCreateShader(0x8B31), f = GL20C.glCreateShader(0x8B30);
        GL20C.glShaderSource(v, 1, vsSrc, 0L);
        GL20C.glCompileShader(v);
        GL20C.glGetShaderiv(v, 0x8B81, out); // GL_COMPILE_STATUS
        if (GLBridge.getInt(out) == 0) { System.out.println("[失败] 顶点着色器编译失败"); System.exit(1); }
        GL20C.glShaderSource(f, 1, fsSrc, 0L);
        GL20C.glCompileShader(f);
        GL20C.glGetShaderiv(f, 0x8B81, out);
        if (GLBridge.getInt(out) == 0) { System.out.println("[失败] 片元着色器编译失败"); System.exit(1); }

        int prog = GL20C.glCreateProgram();
        GL20C.glAttachShader(prog, v);
        GL20C.glAttachShader(prog, f);
        GL20C.glLinkProgram(prog);
        GL20C.glGetProgramiv(prog, 0x8B82, out); // GL_LINK_STATUS
        if (GLBridge.getInt(out) == 0) { System.out.println("[失败] 程序链接失败"); System.exit(1); }
        GL20C.glUseProgram(prog);
        int loc = GL20C.glGetUniformLocation(prog, GLBridge.allocCString("uColor"));
        GL20C.glUniform4f(loc, 0.90f, 0.35f, 0.85f, 1.0f);

        float[] tri = { -1.0f, -1.0f, -0.1f, -1.0f, -0.55f, 0.9f };
        long triAddr = GLBridge.allocBytes(tri.length * 4);
        GLBridge.putFloats(triAddr, tri);

        long vaoOut = GLBridge.allocBytes(4), vboOut = GLBridge.allocBytes(4);
        GL30C.glGenVertexArrays(1, vaoOut);
        GL30C.glBindVertexArray(GLBridge.getInt(vaoOut));
        GL15C.glGenBuffers(1, vboOut);
        GL15C.glBindBuffer(0x8892, GLBridge.getInt(vboOut)); // GL_ARRAY_BUFFER
        GL15C.glBufferData(0x8892, tri.length * 4L, triAddr, 0x88E4); // GL_STATIC_DRAW
        GL20C.glEnableVertexAttribArray(0);
        GL20C.glVertexAttribPointer(0, 2, 0x1406, (byte) 0, 8, 0L); // GL_FLOAT, normalized=false, stride=8
        GL11C.glDrawArrays(0x0004, 0, 3); // GL_TRIANGLES
        GL11C.glFinish();

        long px = GLBridge.allocBytes(W * H * 4);
        GL11C.glReadPixels(0, 0, W, H, 0x1908, 0x1401, px); // GL_RGBA, GL_UNSIGNED_BYTE
        int err = GL11C.glGetError();

        int pi = (H / 2 * W + W / 4) * 4;      // 三角形内
        int po = (H / 4 * W + W * 3 / 4) * 4;  // 清屏区
        int ir = GLBridge.getByte(px + pi), ig = GLBridge.getByte(px + pi + 1), ib = GLBridge.getByte(px + pi + 2);
        int or = GLBridge.getByte(px + po), og = GLBridge.getByte(px + po + 1), ob = GLBridge.getByte(px + po + 2);
        System.out.printf("三角形内像素: (%d, %d, %d)  期望 ≈ (230, 89, 217)%n", ir, ig, ib);
        System.out.printf("清屏区像素  : (%d, %d, %d)  期望 ≈ (26, 41, 56)%n", or, og, ob);
        check("被劫持的 Java 程序（未重编译、无真实 LWJGL）画出了 FeatherRender 的像素",
            err == 0
                && Math.abs(ir - 230) <= 1 && Math.abs(ig - 89) <= 1 && Math.abs(ib - 217) <= 1
                && Math.abs(or - 26) <= 1 && Math.abs(og - 41) <= 1 && Math.abs(ob - 56) <= 1);

        // 伪装档案同样在劫持后的调用里生效
        long intOut = GLBridge.allocBytes(4);
        GLBridge.disguise("featherrender");
        GL11C.glGetIntegerv(0x821C, intOut); // GL_MINOR_VERSION
        int min0 = GLBridge.getInt(intOut);
        String persona0 = GLBridge.persona();
        int rc = GLBridge.disguise("opengl-4.6");
        GL11C.glGetIntegerv(0x821C, intOut);
        int min1 = GLBridge.getInt(intOut);
        String persona1 = GLBridge.persona();
        System.out.println("默认伪装档案: " + persona0);
        System.out.println("伪装后档案  : " + persona1);
        check("被劫持的 Java 程序里 fr_gl_disguise(\"opengl-4.6\") 同样生效（minor 5 → 6）",
            rc == 0 && min0 == 5 && min1 == 6);
        GLBridge.disguise("featherrender");

        System.out.println((failures == 0 ? "[通过]" : "[失败]") + " 字节码劫持验证：失败 " + failures + " 项");
        System.exit(failures == 0 ? 0 : 1);
    }
}
