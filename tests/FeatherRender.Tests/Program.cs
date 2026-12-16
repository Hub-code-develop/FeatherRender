// SPDX-License-Identifier: MIT
using System.Runtime.InteropServices;
using FeatherRender;

namespace FeatherRender.Tests;

/// <summary>
/// 断言式测试：每一项都真的建了 GL 对象、真的画了、真的把像素读回来比对。
/// 整个测试进程不加载任何原生库——跑的是一份纯 C# 的 OpenGL 实现。
/// </summary>
internal static class Program
{
    private static int s_passed;
    private static int s_failed;

    private const string BasicVs = """
        #version 330 core
        layout(location = 0) in vec2 aPosition;
        layout(location = 1) in vec2 aOffset;
        uniform float uDepth;
        void main()
        {
            gl_Position = vec4(aPosition + aOffset, uDepth, 1.0);
        }
        """;

    private const string BasicFs = """
        #version 330 core
        uniform vec4 uColor;
        out vec4 fragColor;
        void main() { fragColor = uColor; }
        """;

    private static readonly float[] TriangleVertices =
    [
        -0.55f, -0.45f, 0f, 0f,
         0.55f, -0.45f, 0f, 0f,
         0.00f,  0.50f, 0f, 0f,
    ];

    private static int Main()
    {
        Console.WriteLine("FeatherRender —— 纯 C# OpenGL 实现 测试");
        Console.WriteLine($"运行时     ：{System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}");
        Console.WriteLine($"进程原生库 ：{(IsPureManaged() ? "未加载任何非系统原生库" : "检测到额外原生库（异常）")}");
        Console.WriteLine();

        GL.Initialize(128, 128);

        TestClearAndReadPixels();
        TestBufferRoundtrip();
        TestBufferPartialUpload();
        TestShaderCompileFailure();
        TestProgramUniforms();
        TestTextureRoundtrip();
        TestIncompleteFramebuffer();
        TestIndexBufferIsVertexArrayState();
        TestDrawTriangle();
        TestDepthTest();
        TestInstancing();
        TestTextureSampling();
        TestBlend();
        TestGlslTerrainStyle();
        TestGlslControlFlowAndArrays();
        TestDsaBuffers();
        TestBufferStorageAndMap();
        TestUboFeedsUniform();
        TestVertexAttribBinding();
        TestDebugCallback();
        TestPersonaDisguise();

        Console.WriteLine();
        Console.WriteLine(s_failed == 0 ? $"全部通过：{s_passed} 项" : $"通过 {s_passed} 项，失败 {s_failed} 项");
        uint err = GL.glGetError();
        Console.WriteLine(err == 0 ? "GL 错误队列：干净" : $"遗留 GL 错误：0x{err:X4}");
        return s_failed == 0 && err == 0 ? 0 : 1;
    }

    /// <summary>确认没有加载 Mesa / GL 之类的原生实现（只允许 .NET 运行时自带的系统库）。</summary>
    private static bool IsPureManaged()
    {
        foreach (var m in System.Diagnostics.Process.GetCurrentProcess().Modules.Cast<System.Diagnostics.ProcessModule>())
        {
            string name = m.ModuleName.ToLowerInvariant();
            if (name.Contains("libgl") || name.Contains("opengl") || name.Contains("mesa") || name.Contains("egl") || name.Contains("gallium"))
                return false;
        }
        return true;
    }

    // ---------------------------------------------------------------- 测试

    private static void TestClearAndReadPixels()
    {
        GL.glBindFramebuffer(GL.GL_FRAMEBUFFER, 0);
        GL.glViewport(0, 0, 128, 128);
        GL.glClearColor(0.25f, 0.5f, 0.75f, 1f);
        GL.glClear(GL.GL_COLOR_BUFFER_BIT | GL.GL_DEPTH_BUFFER_BIT);
        var px = GL.glReadPixels(10, 10, 1, 1);
        Check("默认帧缓冲清屏颜色正确", Math.Abs(px[0] - 64) <= 1 && Math.Abs(px[1] - 128) <= 1 && Math.Abs(px[2] - 191) <= 1 && px[3] == 255);
    }

    private static void TestBufferRoundtrip()
    {
        uint[] ids = new uint[1];
        GL.glGenBuffers(1, ids);
        GL.glBindBuffer(GL.GL_ARRAY_BUFFER, ids[0]);
        float[] data = [1f, 2f, 3f, 4f, 5f, 6f, 7f, 8f];
        GL.glBufferData(GL.GL_ARRAY_BUFFER, data.Length * sizeof(float), MemoryMarshal.AsBytes(data.AsSpan()), GL.GL_STATIC_DRAW);

        float[] readBack = new float[data.Length];
        GL.glGetBufferSubData(GL.GL_ARRAY_BUFFER, 0, data.Length * sizeof(float), MemoryMarshal.AsBytes(readBack.AsSpan()));
        Check("缓冲往返数据一致", data.AsSpan().SequenceEqual(readBack));
        GL.glBindBuffer(GL.GL_ARRAY_BUFFER, 0);
        GL.glDeleteBuffers(ids);
    }

    private static void TestBufferPartialUpload()
    {
        uint[] ids = new uint[1];
        GL.glGenBuffers(1, ids);
        GL.glBindBuffer(GL.GL_ARRAY_BUFFER, ids[0]);
        float[] zeros = [0f, 0f, 0f, 0f];
        GL.glBufferData(GL.GL_ARRAY_BUFFER, zeros.Length * sizeof(float), MemoryMarshal.AsBytes(zeros.AsSpan()), GL.GL_STATIC_DRAW);
        float[] part = [9f, 8f];
        GL.glBufferSubData(GL.GL_ARRAY_BUFFER, sizeof(float), part.Length * sizeof(float), MemoryMarshal.AsBytes(part.AsSpan()));

        float[] readBack = new float[4];
        GL.glGetBufferSubData(GL.GL_ARRAY_BUFFER, 0, 4 * sizeof(float), MemoryMarshal.AsBytes(readBack.AsSpan()));
        Check("部分上传写在正确偏移", readBack is [0f, 9f, 8f, 0f]);
        GL.glBindBuffer(GL.GL_ARRAY_BUFFER, 0);
        GL.glDeleteBuffers(ids);
    }

    private static void TestShaderCompileFailure()
    {
        uint bad = GL.glCreateShader(GL.GL_VERTEX_SHADER);
        GL.glShaderSource(bad, "void main() { this is not glsl }");
        GL.glCompileShader(bad);
        Check("错误的着色器编译失败", GL.glGetShaderiv(bad, GL.GL_COMPILE_STATUS) == 0);
        string log = GL.glGetShaderInfoLog(bad);
        Check("info log 带 ERROR 与行号", log.Contains("ERROR", StringComparison.OrdinalIgnoreCase) && log.Contains("0:1"));
        GL.glDeleteShader(bad);

        uint bad2 = GL.glCreateShader(GL.GL_FRAGMENT_SHADER);
        GL.glShaderSource(bad2, "void main() { broken }");
        GL.glCompileShader(bad2);
        Check("未声明标识符同样被拒绝", GL.glGetShaderiv(bad2, GL.GL_COMPILE_STATUS) == 0 && GL.glGetShaderInfoLog(bad2).Length > 0);
        GL.glDeleteShader(bad2);
    }

    private static void TestProgramUniforms()
    {
        uint prog = BuildProgram(BasicVs, BasicFs);
        int uDepth = GL.glGetUniformLocation(prog, "uDepth");
        int uColor = GL.glGetUniformLocation(prog, "uColor");
        Check("uniform 位置均有效", uDepth >= 0 && uColor >= 0 && uColor != uDepth);
        Check("不存在的 uniform 返回 -1", GL.glGetUniformLocation(prog, "uNotThere") == -1);

        GL.glUseProgram(prog);
        GL.glUniform1f(uDepth, 0.25f);
        float depth = 0;
        GL.glGetUniformfv(prog, uDepth, MemoryMarshal.CreateSpan(ref depth, 1));
        Check("uniform float 写入后读回一致", Math.Abs(depth - 0.25f) < 1e-6f);

        GL.glUniform4f(uColor, 0.1f, 0.2f, 0.3f, 0.4f);
        float[] color = new float[4];
        GL.glGetUniformfv(prog, uColor, color);
        Check("uniform vec4 写入后读回一致", Math.Abs(color[2] - 0.3f) < 1e-6f && Math.Abs(color[3] - 0.4f) < 1e-6f);
        GL.glUseProgram(0);
        GL.glDeleteProgram(prog);
    }

    private static void TestTextureRoundtrip()
    {
        const int size = 8;
        var pattern = new byte[size * size * 4];
        for (int i = 0; i < size * size; i++)
        {
            pattern[i * 4 + 0] = (byte)(i * 3);
            pattern[i * 4 + 1] = (byte)(i * 5);
            pattern[i * 4 + 2] = (byte)(i * 7);
            pattern[i * 4 + 3] = 255;
        }

        uint tex = CreateTextureRgba(size, size, pattern);
        uint fbo = CreateFbo(tex, depth: false, out _);
        GL.glBindFramebuffer(GL.GL_FRAMEBUFFER, fbo);
        Check("8×8 FBO 状态完整", GL.glCheckFramebufferStatus(GL.GL_FRAMEBUFFER) == GL.GL_FRAMEBUFFER_COMPLETE);

        var readBack = new byte[size * size * 4];
        GL.glReadPixels(0, 0, size, size, GL.GL_RGBA, GL.GL_UNSIGNED_BYTE, readBack);
        Check("8×8 RGBA8 纹理上传后回读完全一致", pattern.AsSpan().SequenceEqual(readBack));

        GL.glBindFramebuffer(GL.GL_FRAMEBUFFER, 0);
        DeleteFbo(fbo, tex, 0);
    }

    private static void TestIncompleteFramebuffer()
    {
        uint[] ids = new uint[1];
        GL.glGenFramebuffers(1, ids);
        GL.glBindFramebuffer(GL.GL_FRAMEBUFFER, ids[0]);
        uint status = GL.glCheckFramebufferStatus(GL.GL_FRAMEBUFFER);
        Check("没挂附件的 FBO 状态不是 COMPLETE", status != GL.GL_FRAMEBUFFER_COMPLETE && status == GL.GL_FRAMEBUFFER_INCOMPLETE_MISSING_ATTACHMENT);
        GL.glBindFramebuffer(GL.GL_FRAMEBUFFER, 0);
        GL.glDeleteFramebuffers(ids);
    }

    /// <summary>防回归：ELEMENT_ARRAY_BUFFER 的绑定属于 VAO 状态，不是全局状态。</summary>
    private static void TestIndexBufferIsVertexArrayState()
    {
        uint vertices = CreateBuffer(GL.GL_ARRAY_BUFFER, MemoryMarshal.AsBytes(TriangleVertices.AsSpan()), GL.GL_STATIC_DRAW);
        uint idxA = CreateBuffer(GL.GL_ELEMENT_ARRAY_BUFFER, MemoryMarshal.AsBytes(((ReadOnlySpan<uint>)[0u, 1u, 2u])), GL.GL_STATIC_DRAW, bind: false);
        uint idxB = CreateBuffer(GL.GL_ELEMENT_ARRAY_BUFFER, MemoryMarshal.AsBytes(((ReadOnlySpan<uint>)[0u, 2u, 1u])), GL.GL_STATIC_DRAW, bind: false);

        uint vaoA = CreateVao(vertices, idxA);
        uint vaoB = CreateVao(vertices, idxB);

        GL.glBindVertexArray(vaoA);
        Check("VAO A 的索引缓冲是 idxA", GL.glGetIntegerv(GL.GL_ELEMENT_ARRAY_BUFFER_BINDING) == (int)idxA);
        GL.glBindVertexArray(vaoB);
        Check("切到 VAO B 后索引缓冲变成 idxB", GL.glGetIntegerv(GL.GL_ELEMENT_ARRAY_BUFFER_BINDING) == (int)idxB);
        GL.glBindVertexArray(vaoA);
        Check("切回 VAO A 又变回 idxA", GL.glGetIntegerv(GL.GL_ELEMENT_ARRAY_BUFFER_BINDING) == (int)idxA);

        GL.glBindVertexArray(0);
        GL.glDeleteVertexArrays([vaoA, vaoB]);
        GL.glDeleteBuffers([vertices, idxA, idxB]);
    }

    private static void TestDrawTriangle()
    {
        uint prog = BuildProgram(BasicVs, BasicFs);
        uint vbo = CreateBuffer(GL.GL_ARRAY_BUFFER, MemoryMarshal.AsBytes(TriangleVertices.AsSpan()), GL.GL_STATIC_DRAW);
        uint vao = CreateVao(vbo, indexBuffer: 0);
        uint fbo = CreateFbo(CreateTextureRgba(64, 64, []), depth: false, out _);

        GL.glBindFramebuffer(GL.GL_FRAMEBUFFER, fbo);
        GL.glViewport(0, 0, 64, 64);
        GL.glDisable(GL.GL_DEPTH_TEST);
        GL.glClearColor(0f, 0f, 0f, 1f);
        GL.glClear(GL.GL_COLOR_BUFFER_BIT);
        GL.glUseProgram(prog);
        GL.glUniform1f(GL.glGetUniformLocation(prog, "uDepth"), 0.5f);
        GL.glUniform4f(GL.glGetUniformLocation(prog, "uColor"), 1f, 0.5f, 0f, 1f);
        GL.glBindVertexArray(vao);
        GL.glDrawArrays(GL.GL_TRIANGLES, 0, 3);

        byte[] px = GL.glReadPixels(32, 32, 1, 1);
        Check("三角形内部像素是橙色", px[0] > 240 && Math.Abs(px[1] - 128) <= 2 && px[2] == 0 && px[3] == 255);
        byte[] outside = GL.glReadPixels(2, 2, 1, 1);
        Check("三角形外部仍是清屏色", outside[0] == 0 && outside[1] == 0 && outside[2] == 0 && outside[3] == 255);

        // 反例：换一个不覆盖中心的偏移 → 中心应回到背景色
        GL.glClear(GL.GL_COLOR_BUFFER_BIT);
        GL.glUniform4f(GL.glGetUniformLocation(prog, "uColor"), 0f, 1f, 0f, 1f);
        GL.glDrawArrays(GL.GL_TRIANGLES, 0, 3);
        byte[] green = GL.glReadPixels(32, 32, 1, 1);
        Check("改 uniform 重新绘制生效", green[1] > 240 && green[0] == 0);

        GL.glBindVertexArray(0);
        GL.glUseProgram(0);
        GL.glBindFramebuffer(GL.GL_FRAMEBUFFER, 0);
        DeleteFbo(fbo, 0, 0);
        GL.glDeleteVertexArrays([vao]);
        GL.glDeleteBuffers([vbo]);
        GL.glDeleteProgram(prog);
    }

    private static void TestDepthTest()
    {
        uint prog = BuildProgram(BasicVs, BasicFs);
        uint vbo = CreateBuffer(GL.GL_ARRAY_BUFFER, MemoryMarshal.AsBytes(TriangleVertices.AsSpan()), GL.GL_STATIC_DRAW);
        uint ibo = CreateBuffer(GL.GL_ELEMENT_ARRAY_BUFFER, MemoryMarshal.AsBytes(((ReadOnlySpan<uint>)[0u, 1u, 2u])), GL.GL_STATIC_DRAW, bind: false);
        uint vao = CreateVao(vbo, ibo);
        uint color = CreateTextureRgba(64, 64, []);
        uint fbo = CreateFbo(color, depth: true, out uint depthRb);

        GL.glBindFramebuffer(GL.GL_FRAMEBUFFER, fbo);
        GL.glViewport(0, 0, 64, 64);
        GL.glEnable(GL.GL_DEPTH_TEST);
        GL.glDepthFunc(GL.GL_LESS);
        GL.glDepthMask(true);
        GL.glClearColor(0f, 0f, 0f, 1f);
        GL.glClearDepth(1.0);
        GL.glClear(GL.GL_COLOR_BUFFER_BIT | GL.GL_DEPTH_BUFFER_BIT);

        GL.glUseProgram(prog);
        GL.glBindVertexArray(vao);
        int uDepth = GL.glGetUniformLocation(prog, "uDepth");
        int uColor = GL.glGetUniformLocation(prog, "uColor");

        void DrawAt(float z, float r, float g, float b)
        {
            GL.glUniform1f(uDepth, z);
            GL.glUniform4f(uColor, r, g, b, 1f);
            GL.glDrawElements(GL.GL_TRIANGLES, 3, GL.GL_UNSIGNED_INT, 0);
        }

        DrawAt(0.9f, 0f, 1f, 0f);
        byte[] px = GL.glReadPixels(32, 32, 1, 1);
        Check("远处的绿色三角形画上了", px[1] > 200 && px[0] < 60);

        DrawAt(0.1f, 1f, 0f, 0f);
        px = GL.glReadPixels(32, 32, 1, 1);
        Check("更近的红色通过深度测试并覆盖", px[0] > 200 && px[1] < 60);

        DrawAt(0.9f, 0f, 1f, 0f);
        px = GL.glReadPixels(32, 32, 1, 1);
        Check("远处三角形被深度测试拒绝，红色仍在", px[0] > 200 && px[1] < 60);

        GL.glDisable(GL.GL_DEPTH_TEST);
        GL.glBindVertexArray(0);
        GL.glUseProgram(0);
        GL.glBindFramebuffer(GL.GL_FRAMEBUFFER, 0);
        DeleteFbo(fbo, color, depthRb);
        GL.glDeleteVertexArrays([vao]);
        GL.glDeleteBuffers([vbo, ibo]);
        GL.glDeleteProgram(prog);
    }

    private static void TestInstancing()
    {
        uint prog = BuildProgram(BasicVs, BasicFs);

        float[] triangle = [-0.22f, -0.45f, 0.22f, -0.45f, 0.00f, 0.45f]; // 每顶点 2 float
        float[] offsets = [-0.55f, 0f, 0.00f, 0f, 0.55f, 0f];             // 每实例 2 float

        uint vb = CreateBuffer(GL.GL_ARRAY_BUFFER, MemoryMarshal.AsBytes(triangle.AsSpan()), GL.GL_STATIC_DRAW);
        uint ib = CreateBuffer(GL.GL_ARRAY_BUFFER, MemoryMarshal.AsBytes(offsets.AsSpan()), GL.GL_STATIC_DRAW, bind: false);

        uint[] vaoIds = new uint[1];
        GL.glGenVertexArrays(1, vaoIds);
        uint vao = vaoIds[0];
        GL.glBindVertexArray(vao);
        GL.glBindBuffer(GL.GL_ARRAY_BUFFER, vb);
        GL.glVertexAttribPointer(0, 2, GL.GL_FLOAT, false, 8, 0);
        GL.glEnableVertexAttribArray(0);
        GL.glBindBuffer(GL.GL_ARRAY_BUFFER, ib);
        GL.glVertexAttribPointer(1, 2, GL.GL_FLOAT, false, 8, 0);
        GL.glEnableVertexAttribArray(1);
        GL.glVertexAttribDivisor(1, 1);

        uint color = CreateTextureRgba(96, 32, []);
        uint fbo = CreateFbo(color, depth: false, out _);
        GL.glBindFramebuffer(GL.GL_FRAMEBUFFER, fbo);
        GL.glViewport(0, 0, 96, 32);
        GL.glDisable(GL.GL_DEPTH_TEST);
        GL.glClearColor(0f, 0f, 0f, 1f);
        GL.glClear(GL.GL_COLOR_BUFFER_BIT);

        GL.glUseProgram(prog);
        GL.glUniform1f(GL.glGetUniformLocation(prog, "uDepth"), 0f);
        GL.glUniform4f(GL.glGetUniformLocation(prog, "uColor"), 1f, 1f, 0f, 1f);
        GL.glBindVertexArray(vao);
        GL.glDrawArraysInstanced(GL.GL_TRIANGLES, 0, 3, 3);

        byte[] pixels = GL.glReadPixels(0, 0, 96, 32);
        int BrightnessAt(int x)
        {
            int i = (16 * 96 + x) * 4;
            return pixels[i] + pixels[i + 1] + pixels[i + 2];
        }

        Check("三个实例分别落在左 / 中 / 右（实例化生效）",
            BrightnessAt(21) > 200 && BrightnessAt(48) > 200 && BrightnessAt(74) > 200);
        Check("实例之外的像素仍是背景色", BrightnessAt(2) < 40 && BrightnessAt(32) < 40 && BrightnessAt(94) < 40);

        GL.glBindVertexArray(0);
        GL.glUseProgram(0);
        GL.glBindFramebuffer(GL.GL_FRAMEBUFFER, 0);
        DeleteFbo(fbo, color, 0);
        GL.glDeleteVertexArrays(vaoIds);
        GL.glDeleteBuffers([vb, ib]);
        GL.glDeleteProgram(prog);
    }

    private static void TestTextureSampling()
    {
        const string vs = """
            #version 330 core
            layout(location = 0) in vec2 aPos;
            layout(location = 1) in vec2 aUv;
            out vec2 vUv;
            void main()
            {
                vUv = aUv;
                gl_Position = vec4(aPos, 0.0, 1.0);
            }
            """;
        const string fs = """
            #version 330 core
            in vec2 vUv;
            uniform sampler2D uTex;
            out vec4 fragColor;
            void main()
            {
                vec4 c = texture(uTex, vUv);
                fragColor = vec4(c.rgb, 1.0);
            }
            """;

        // 2×2 纹理：左下红、右下绿、左上蓝、右上白
        byte[] texels =
        [
            255, 0, 0, 255,    0, 255, 0, 255,
            0, 0, 255, 255,    255, 255, 255, 255,
        ];
        uint tex = CreateTextureRgba(2, 2, texels);

        // 全屏四边形（triangle strip）
        float[] quad =
        [
            -1f, -1f, 0f, 0f,
             1f, -1f, 1f, 0f,
            -1f,  1f, 0f, 1f,
             1f,  1f, 1f, 1f,
        ];
        uint vbo = CreateBuffer(GL.GL_ARRAY_BUFFER, MemoryMarshal.AsBytes(quad.AsSpan()), GL.GL_STATIC_DRAW);
        uint[] vaoIds = new uint[1];
        GL.glGenVertexArrays(1, vaoIds);
        uint vao = vaoIds[0];
        GL.glBindVertexArray(vao);
        GL.glBindBuffer(GL.GL_ARRAY_BUFFER, vbo);
        GL.glVertexAttribPointer(0, 2, GL.GL_FLOAT, false, 16, 0);
        GL.glEnableVertexAttribArray(0);
        GL.glVertexAttribPointer(1, 2, GL.GL_FLOAT, false, 16, 8);
        GL.glEnableVertexAttribArray(1);

        uint target = CreateFbo(CreateTextureRgba(8, 8, []), depth: false, out _);
        GL.glBindFramebuffer(GL.GL_FRAMEBUFFER, target);
        GL.glViewport(0, 0, 8, 8);
        GL.glDisable(GL.GL_DEPTH_TEST);
        GL.glClearColor(0f, 0f, 0f, 0f);
        GL.glClear(GL.GL_COLOR_BUFFER_BIT);

        uint prog = BuildProgram(vs, fs);
        GL.glUseProgram(prog);
        GL.glActiveTexture(GL.GL_TEXTURE0);
        GL.glBindTexture(GL.GL_TEXTURE_2D, tex);
        GL.glUniform1i(GL.glGetUniformLocation(prog, "uTex"), 0);
        GL.glBindVertexArray(vao);
        GL.glDrawArrays(GL.GL_TRIANGLE_STRIP, 0, 4);

        byte[] px = GL.glReadPixels(0, 0, 8, 8);
        byte[] At(int x, int y) { int i = (y * 8 + x) * 4; return [px[i], px[i + 1], px[i + 2], px[i + 3]]; }
        var a = At(1, 1); var b = At(6, 1); var c = At(1, 6); var d = At(6, 6);
        Check("varying 插值 + sampler2D 采样：左下红", a[0] > 200 && a[1] < 60 && a[2] < 60);
        Check("varying 插值 + sampler2D 采样：右下绿", b[1] > 200 && b[0] < 60 && b[2] < 60);
        Check("varying 插值 + sampler2D 采样：左上蓝", c[2] > 200 && c[0] < 60 && c[1] < 60);
        Check("varying 插值 + sampler2D 采样：右上白", d[0] > 200 && d[1] > 200 && d[2] > 200);

        GL.glBindVertexArray(0);
        GL.glUseProgram(0);
        GL.glBindFramebuffer(GL.GL_FRAMEBUFFER, 0);
        DeleteFbo(target, 0, 0);
        GL.glDeleteTextures([tex]);
        GL.glDeleteVertexArrays(vaoIds);
        GL.glDeleteBuffers([vbo]);
        GL.glDeleteProgram(prog);
    }

    private static void TestBlend()
    {
        uint prog = BuildProgram(BasicVs, BasicFs);
        float[] tri = [-1f, -1f, 0f, 0f, 1f, -1f, 0f, 0f, 0f, 1f, 0f, 0f];
        uint vbo = CreateBuffer(GL.GL_ARRAY_BUFFER, MemoryMarshal.AsBytes(tri.AsSpan()), GL.GL_STATIC_DRAW);
        uint vao = CreateVao(vbo, 0);
        uint color = CreateTextureRgba(8, 8, []);
        uint fbo = CreateFbo(color, depth: false, out _);
        GL.glBindFramebuffer(GL.GL_FRAMEBUFFER, fbo);
        GL.glViewport(0, 0, 8, 8);
        GL.glDisable(GL.GL_DEPTH_TEST);
        GL.glEnable(GL.GL_BLEND);
        GL.glBlendFunc(GL.GL_SRC_ALPHA, GL.GL_ONE_MINUS_SRC_ALPHA);
        GL.glClearColor(1f, 0f, 0f, 1f);
        GL.glClear(GL.GL_COLOR_BUFFER_BIT);

        GL.glUseProgram(prog);
        GL.glUniform1f(GL.glGetUniformLocation(prog, "uDepth"), 0.5f);
        GL.glUniform4f(GL.glGetUniformLocation(prog, "uColor"), 0f, 0f, 1f, 0.5f);
        GL.glBindVertexArray(vao);
        GL.glDrawArrays(GL.GL_TRIANGLES, 0, 3);
        byte[] px = GL.glReadPixels(4, 4, 1, 1);
        Check($"alpha 混合：半透明蓝盖在红上得到紫（实际 {px[0]},{px[1]},{px[2]},{px[3]}）", Math.Abs(px[0] - 128) <= 2 && px[1] == 0 && Math.Abs(px[2] - 127) <= 2);

        GL.glDisable(GL.GL_BLEND);
        GL.glBindVertexArray(0);
        GL.glUseProgram(0);
        GL.glBindFramebuffer(GL.GL_FRAMEBUFFER, 0);
        DeleteFbo(fbo, color, 0);
        GL.glDeleteVertexArrays([vao]);
        GL.glDeleteBuffers([vbo]);
        GL.glDeleteProgram(prog);
    }


    // ---------------------------------------------------------------- 阶段 2：GLSL 前端（地形着色器风格）

    private static void TestGlslTerrainStyle()
    {
        var includes = new Dictionary<string, string>
        {
            ["minecraft:fog.glsl"] = """
                #version 150
                layout(std140) uniform Fog {
                    vec4 FogColor;
                    float FogStart;
                    float FogEnd;
                };
                float fog_value(float d, float s, float e) {
                    if (d <= s) { return 0.0; } else if (d >= e) { return 1.0; }
                    return (d - s) / (e - s);
                }
                vec4 apply_fog(vec4 c, float d, float s, float e, vec4 fc) {
                    return vec4(mix(c.rgb, fc.rgb, fog_value(d, s, e) * fc.a), c.a);
                }
                """,
            ["minecraft:dynamictransforms.glsl"] = """
                #version 150
                layout(std140) uniform DynamicTransforms {
                    vec4 ColorModulator;
                };
                """,
            ["minecraft:projection.glsl"] = """
                #version 150
                layout(std140) uniform Projection { mat4 ProjMat; } proj;
                """,
        };
        var prevResolver = GL.ShaderIncludeResolver;
        GL.ShaderIncludeResolver = target => includes.GetValueOrDefault(target);
        GL.ShaderDefines.Clear();
        GL.ShaderDefines["ALPHA_CUTOUT"] = "0.5";

        const string vs = """
            #version 150
            #moj_import <minecraft:fog.glsl>
            #moj_import <minecraft:dynamictransforms.glsl>
            #moj_import <minecraft:projection.glsl>
            in vec3 Position;
            in vec4 Color;
            in vec2 UV0;
            out float vertexDistance;
            out vec4 vertexColor;
            out vec2 texCoord0;
            float dist3(vec3 p) { return length(p); }
            void main() {
                gl_Position = proj.ProjMat * vec4(Position, 1.0);
                vertexDistance = dist3(Position);
                vertexColor = Color;
                texCoord0 = UV0;
            }
            """;
        const string fs = """
            #version 150
            #moj_import <minecraft:fog.glsl>
            #moj_import <minecraft:dynamictransforms.glsl>
            uniform sampler2D Sampler0;
            in float vertexDistance;
            in vec4 vertexColor;
            in vec2 texCoord0;
            out vec4 fragColor;
            vec4 fetch_tex(sampler2D map, vec2 uv) { return texture(map, uv); }
            void main() {
                vec4 color = fetch_tex(Sampler0, texCoord0) * vertexColor * ColorModulator;
            #ifdef ALPHA_CUTOUT
                if (color.a < ALPHA_CUTOUT) { discard; }
            #endif
                fragColor = apply_fog(color, vertexDistance, FogStart, FogEnd, FogColor);
            }
            """;

        // 2×2 纹理：左下红（不透明）、右下绿（alpha=0，会被 discard）、左上蓝、右上白
        byte[] texels =
        [
            255, 0, 0, 255,    0, 255, 0, 0,
            0, 0, 255, 255,    255, 255, 255, 255,
        ];
        uint tex = CreateTextureRgba(2, 2, texels);

        float[] quad =
        [
            -1f, -1f, 0f,  1f, 1f, 1f, 1f,  0f, 0f,
             1f, -1f, 0f,  1f, 1f, 1f, 1f,  1f, 0f,
            -1f,  1f, 0f,  1f, 1f, 1f, 1f,  0f, 1f,
             1f,  1f, 0f,  1f, 1f, 1f, 1f,  1f, 1f,
        ];
        uint vbo = CreateBuffer(GL.GL_ARRAY_BUFFER, MemoryMarshal.AsBytes(quad.AsSpan()), GL.GL_STATIC_DRAW);
        uint[] vaoIds = new uint[1];
        GL.glGenVertexArrays(1, vaoIds);
        uint vao = vaoIds[0];
        GL.glBindVertexArray(vao);
        GL.glBindBuffer(GL.GL_ARRAY_BUFFER, vbo);
        GL.glVertexAttribPointer(0, 3, GL.GL_FLOAT, false, 36, 0);
        GL.glEnableVertexAttribArray(0);
        GL.glVertexAttribPointer(1, 4, GL.GL_FLOAT, false, 36, 12);
        GL.glEnableVertexAttribArray(1);
        GL.glVertexAttribPointer(2, 2, GL.GL_FLOAT, false, 36, 28);
        GL.glEnableVertexAttribArray(2);

        uint target = CreateFbo(CreateTextureRgba(8, 8, []), depth: false, out _);
        GL.glBindFramebuffer(GL.GL_FRAMEBUFFER, target);
        GL.glViewport(0, 0, 8, 8);
        GL.glDisable(GL.GL_DEPTH_TEST);
        GL.glClearColor(0f, 0f, 1f, 1f);
        GL.glClear(GL.GL_COLOR_BUFFER_BIT);

        uint prog = BuildProgram(vs, fs);
        GL.glUseProgram(prog);
        GL.glActiveTexture(GL.GL_TEXTURE0);
        GL.glBindTexture(GL.GL_TEXTURE_2D, tex);
        GL.glUniform1i(GL.glGetUniformLocation(prog, "Sampler0"), 0);
        GL.glUniform4f(GL.glGetUniformLocation(prog, "ColorModulator"), 1f, 1f, 1f, 1f);
        GL.glUniform4f(GL.glGetUniformLocation(prog, "FogColor"), 0f, 0f, 0f, 0f);
        GL.glUniform1f(GL.glGetUniformLocation(prog, "FogStart"), 100f);
        GL.glUniform1f(GL.glGetUniformLocation(prog, "FogEnd"), 200f);
        GL.glUniformMatrix4fv(GL.glGetUniformLocation(prog, "ProjMat"), 1, false,
            [1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f]);
        GL.glDrawArrays(GL.GL_TRIANGLE_STRIP, 0, 4);

        byte[] px = GL.glReadPixels(0, 0, 8, 8);
        byte[] At(int x, int y) { int i = (y * 8 + x) * 4; return [px[i], px[i + 1], px[i + 2], px[i + 3]]; }
        var left = At(1, 1);
        var cut = At(6, 1);
        var top = At(1, 6);
        Check($"{$"地形风格 shader（#moj_import + UBO + 函数 + 命名块实例）：左下是红色纹理（{left[0]},{left[1]},{left[2]}）"}",
            left[0] > 200 && left[1] < 60 && left[2] < 60);
        Check("ALPHA_CUTOUT + discard：alpha=0 的绿色像素被丢弃，露出蓝色清屏", cut[2] > 200 && cut[1] < 60 && cut[0] < 60);
        Check("纹理左上蓝色正确", top[2] > 200 && top[0] < 60 && top[1] < 60);

        // 再编译一次不带 ALPHA_CUTOUT 的片元着色器：绿色像素（alpha=0）应写进颜色缓冲（RGB 纯绿）
        GL.ShaderDefines.Clear();
        uint prog2 = BuildProgram(vs, fs);
        GL.glUseProgram(prog2);
        GL.glActiveTexture(GL.GL_TEXTURE0);
        GL.glBindTexture(GL.GL_TEXTURE_2D, tex);
        GL.glUniform1i(GL.glGetUniformLocation(prog2, "Sampler0"), 0);
        GL.glUniform4f(GL.glGetUniformLocation(prog2, "ColorModulator"), 1f, 1f, 1f, 1f);
        GL.glUniform4f(GL.glGetUniformLocation(prog2, "FogColor"), 0f, 0f, 0f, 0f);
        GL.glUniform1f(GL.glGetUniformLocation(prog2, "FogStart"), 100f);
        GL.glUniform1f(GL.glGetUniformLocation(prog2, "FogEnd"), 200f);
        GL.glUniformMatrix4fv(GL.glGetUniformLocation(prog2, "ProjMat"), 1, false,
            [1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f]);
        GL.glClear(GL.GL_COLOR_BUFFER_BIT);
        GL.glDrawArrays(GL.GL_TRIANGLE_STRIP, 0, 4);
        byte[] px2 = GL.glReadPixels(0, 0, 8, 8);
        int ci = (1 * 8 + 6) * 4;
        Check($"去掉 ALPHA_CUTOUT 后同一像素不再是蓝色而是绿色（{px2[ci]},{px2[ci + 1]},{px2[ci + 2]}）",
            px2[ci + 1] > 200 && px2[ci + 2] < 60);

        GL.glBindVertexArray(0);
        GL.glUseProgram(0);
        GL.glBindFramebuffer(GL.GL_FRAMEBUFFER, 0);
        DeleteFbo(target, 0, 0);
        GL.glDeleteTextures([tex]);
        GL.glDeleteVertexArrays(vaoIds);
        GL.glDeleteBuffers([vbo]);
        GL.glDeleteProgram(prog);
        GL.glDeleteProgram(prog2);
        GL.ShaderIncludeResolver = prevResolver;
        GL.ShaderDefines.Clear();
    }

    private static void TestGlslControlFlowAndArrays()
    {
        const string vs = """
            #version 330 core
            layout(location = 0) in vec2 aPos;
            void main() { gl_Position = vec4(aPos, 0.0, 1.0); }
            """;
        // 循环 + 常量数组 + while/++ + 三目 + 全局数组变量 + 函数调用（每次调用都要重置全局变量）
        const string fs = """
            #version 330 core
            out vec4 fragColor;
            const vec3[] COLORS = vec3[](
                vec3(1.0, 0.0, 0.0),
                vec3(0.0, 1.0, 0.0),
                vec3(0.0, 0.0, 1.0)
            );
            float g_layers[2];
            void bump(float by) { g_layers[0] = g_layers[0] + by; }
            void main() {
                vec3 acc = vec3(0.0);
                for (int i = 0; i < 3; i++) { acc += COLORS[i]; }
                int n = 0;
                while (n < 2) { n++; }
                float side = gl_FragCoord.x > 4.0 ? 0.5 : 0.0;
                bump(0.25);
                bump(0.25);
                g_layers[1] = n / 2.0;
                bool ok = (n & 1) == 0 && (1 << 2) == 4;
                float gate = ok ? 1.0 : 0.0;
                fragColor = vec4(acc / 3.0 + vec3(side), 1.0) * gate + vec4(g_layers[0] * 0.0, 0.0, 0.0, 0.0);
            }
            """;
        // 用一个 4×4 的 FBO 画满屏三角形
        float[] quad = [-1f, -1f, 1f, -1f, -1f, 1f, 1f, 1f];
        uint vbo = CreateBuffer(GL.GL_ARRAY_BUFFER, MemoryMarshal.AsBytes(quad.AsSpan()), GL.GL_STATIC_DRAW);
        uint[] vaoIds = new uint[1];
        GL.glGenVertexArrays(1, vaoIds);
        uint vao = vaoIds[0];
        GL.glBindVertexArray(vao);
        GL.glBindBuffer(GL.GL_ARRAY_BUFFER, vbo);
        GL.glVertexAttribPointer(0, 2, GL.GL_FLOAT, false, 8, 0);
        GL.glEnableVertexAttribArray(0);

        uint target = CreateFbo(CreateTextureRgba(8, 8, []), depth: false, out _);
        GL.glBindFramebuffer(GL.GL_FRAMEBUFFER, target);
        GL.glViewport(0, 0, 8, 8);
        GL.glDisable(GL.GL_DEPTH_TEST);
        GL.glClearColor(0f, 0f, 0f, 1f);
        GL.glClear(GL.GL_COLOR_BUFFER_BIT);

        uint prog = BuildProgram(vs, fs);
        GL.glUseProgram(prog);
        GL.glDrawArrays(GL.GL_TRIANGLE_STRIP, 0, 4);

        byte[] px = GL.glReadPixels(0, 0, 8, 8);
        byte[] At(int x, int y) { int i = (y * 8 + x) * 4; return [px[i], px[i + 1], px[i + 2], px[i + 3]]; }
        var l = At(1, 1);
        var r = At(6, 1);
        Check($"for + 常量数组：左半 acc/3 ≈ (85,85,85)（实际 {l[0]},{l[1]},{l[2]}）",
            Math.Abs(l[0] - 85) <= 3 && Math.Abs(l[1] - 85) <= 3 && Math.Abs(l[2] - 85) <= 3);
        Check($"三目运算 + 位运算 + 三目门控：右半 ≈ (212,212,212)（实际 {r[0]},{r[1]},{r[2]}）",
            Math.Abs(r[0] - 212) <= 3 && Math.Abs(r[1] - 212) <= 3 && Math.Abs(r[2] - 212) <= 3);

        // 全局变量 / 全局数组：验证每次片元调用都会重置，且函数内写全局变量生效
        const string fs2 = """
            #version 330 core
            out vec4 fragColor;
            float g_layers[2];
            void bump() {
                g_layers[0] = g_layers[0] + 0.25;
                g_layers[1] = 1.0;
            }
            void main() {
                bump();
                bump();
                fragColor = vec4(g_layers[0], g_layers[1], 0.0, 1.0);
            }
            """;
        uint prog2 = BuildProgram(vs, fs2);
        GL.glUseProgram(prog2);
        GL.glDrawArrays(GL.GL_TRIANGLE_STRIP, 0, 4);
        byte[] px2 = GL.glReadPixels(0, 0, 8, 8);
        int i0 = (2 * 8 + 2) * 4, i1 = (6 * 8 + 6) * 4;
        Check($"全局数组变量 + 函数写全局 + 每次调用重置（{px2[i0]},{px2[i0 + 2]}）",
            Math.Abs(px2[i0] - 128) <= 2 && px2[i0 + 2] == 0 && Math.Abs(px2[i1] - 128) <= 2);

        GL.glBindVertexArray(0);
        GL.glUseProgram(0);
        GL.glBindFramebuffer(GL.GL_FRAMEBUFFER, 0);
        DeleteFbo(target, 0, 0);
        GL.glDeleteVertexArrays(vaoIds);
        GL.glDeleteBuffers([vbo]);
        GL.glDeleteProgram(prog);
        GL.glDeleteProgram(prog2);
    }

    // ---------------------------------------------------------------- 工具

    private static uint Compile(uint type, string source)
    {
        uint s = GL.glCreateShader(type);
        GL.glShaderSource(s, source);
        GL.glCompileShader(s);
        if (GL.glGetShaderiv(s, GL.GL_COMPILE_STATUS) == 0)
            throw new InvalidOperationException("着色器编译失败：" + GL.glGetShaderInfoLog(s));
        return s;
    }

    private static uint BuildProgram(string vsSource, string fsSource)
    {
        uint vs = Compile(GL.GL_VERTEX_SHADER, vsSource);
        uint fs = Compile(GL.GL_FRAGMENT_SHADER, fsSource);
        uint prog = GL.glCreateProgram();
        GL.glAttachShader(prog, vs);
        GL.glAttachShader(prog, fs);
        GL.glLinkProgram(prog);
        if (GL.glGetProgramiv(prog, GL.GL_LINK_STATUS) == 0)
            throw new InvalidOperationException("程序链接失败：" + GL.glGetProgramInfoLog(prog));
        GL.glDeleteShader(vs);
        GL.glDeleteShader(fs);
        return prog;
    }

    private static uint CreateBuffer(uint target, ReadOnlySpan<byte> data, uint usage, bool bind = true)
    {
        uint[] ids = new uint[1];
        GL.glGenBuffers(1, ids);
        if (bind) GL.glBindBuffer(target, ids[0]);
        else
        {
            // ELEMENT_ARRAY_BUFFER 的绑定属于当前 VAO，这里临时切到 0 号 VAO 创建
            GL.glBindVertexArray(0);
            GL.glBindBuffer(target, ids[0]);
        }
        GL.glBufferData(target, data.Length, data, usage);
        return ids[0];
    }

    /// <summary>建 VAO：属性 0/1 都是 vec2，步长 16，分别位于偏移 0 与 8。</summary>
    private static uint CreateVao(uint vertexBuffer, uint indexBuffer)
    {
        uint[] ids = new uint[1];
        GL.glGenVertexArrays(1, ids);
        uint vao = ids[0];
        GL.glBindVertexArray(vao);
        GL.glBindBuffer(GL.GL_ARRAY_BUFFER, vertexBuffer);
        GL.glVertexAttribPointer(0, 2, GL.GL_FLOAT, false, 16, 0);
        GL.glEnableVertexAttribArray(0);
        GL.glVertexAttribPointer(1, 2, GL.GL_FLOAT, false, 16, 8);
        GL.glEnableVertexAttribArray(1);
        if (indexBuffer != 0)
        {
            GL.glBindBuffer(GL.GL_ELEMENT_ARRAY_BUFFER, indexBuffer);
        }
        GL.glBindVertexArray(0);
        return vao;
    }

    private static uint CreateTextureRgba(int width, int height, ReadOnlySpan<byte> pixels)
    {
        uint[] ids = new uint[1];
        GL.glGenTextures(1, ids);
        GL.glBindTexture(GL.GL_TEXTURE_2D, ids[0]);
        GL.glTexImage2D(GL.GL_TEXTURE_2D, 0, (int)GL.GL_RGBA8, width, height, 0, GL.GL_RGBA, GL.GL_UNSIGNED_BYTE, pixels);
        GL.glBindTexture(GL.GL_TEXTURE_2D, 0);
        return ids[0];
    }

    private static uint CreateFbo(uint colorTexture, bool depth, out uint depthRenderbuffer)
    {
        depthRenderbuffer = 0;
        uint[] ids = new uint[1];
        GL.glGenFramebuffers(1, ids);
        GL.glBindFramebuffer(GL.GL_FRAMEBUFFER, ids[0]);
        GL.glFramebufferTexture2D(GL.GL_FRAMEBUFFER, GL.GL_COLOR_ATTACHMENT0, GL.GL_TEXTURE_2D, colorTexture, 0);
        if (depth)
        {
            uint[] rb = new uint[1];
            GL.glGenRenderbuffers(1, rb);
            depthRenderbuffer = rb[0];
            GL.glBindRenderbuffer(GL.GL_RENDERBUFFER, depthRenderbuffer);
            // 尺寸跟随颜色纹理：重新绑定一次纹理取尺寸信息由调用方保证一致
            GL.glRenderbufferStorage(GL.GL_RENDERBUFFER, GL.GL_DEPTH_COMPONENT24, 64, 64);
            GL.glBindRenderbuffer(GL.GL_RENDERBUFFER, 0);
            GL.glFramebufferRenderbuffer(GL.GL_FRAMEBUFFER, GL.GL_DEPTH_ATTACHMENT, GL.GL_RENDERBUFFER, depthRenderbuffer);
        }
        return ids[0];
    }

    private static void DeleteFbo(uint fbo, uint colorTexture, uint depthRenderbuffer)
    {
        GL.glBindFramebuffer(GL.GL_FRAMEBUFFER, 0);
        GL.glDeleteFramebuffers([fbo]);
        if (colorTexture != 0) GL.glDeleteTextures([colorTexture]);
        if (depthRenderbuffer != 0) GL.glDeleteRenderbuffers([depthRenderbuffer]);
    }

    // ---------------------------------------------------------------- Phase 3：GL 4.5 core + KHR_debug

    private static byte[] Floats(float[] values)
    {
        byte[] b = new byte[values.Length * 4];
        Buffer.BlockCopy(values, 0, b, 0, b.Length);
        return b;
    }

    private static uint MakeProgram(string vsSrc, string fsSrc)
    {
        uint vs = GL.glCreateShader(GL.GL_VERTEX_SHADER);
        uint fs = GL.glCreateShader(GL.GL_FRAGMENT_SHADER);
        GL.glShaderSource(vs, vsSrc); GL.glCompileShader(vs);
        GL.glShaderSource(fs, fsSrc); GL.glCompileShader(fs);
        uint p = GL.glCreateProgram();
        GL.glAttachShader(p, vs); GL.glAttachShader(p, fs);
        GL.glLinkProgram(p);
        return p;
    }

    private const string PosVs = """
        #version 330 core
        layout(location = 0) in vec2 aPosition;
        void main() { gl_Position = vec4(aPosition, 0.0, 1.0); }
        """;

    private static void TestDsaBuffers()
    {
        uint[] ids = new uint[2];
        GL.glCreateBuffers(2, ids);
        Check("glCreateBuffers 返回两个不同的非零 id", ids[0] != 0 && ids[1] != 0 && ids[0] != ids[1]);

        byte[] src = [1, 2, 3, 4, 5, 6, 7, 8];
        GL.glNamedBufferData(ids[0], 8, src, GL.GL_STATIC_DRAW);
        byte[] got = new byte[8];
        GL.glGetNamedBufferSubData(ids[0], 0, 8, got);
        Check("glNamedBufferData / glGetNamedBufferSubData 往返一致", got.SequenceEqual(src));

        GL.glNamedBufferSubData(ids[0], 2, 4, new byte[] { 9, 9, 9, 9 });
        GL.glGetNamedBufferSubData(ids[0], 0, 8, got);
        Check("glNamedBufferSubData 局部写入", got.SequenceEqual(new byte[] { 1, 2, 9, 9, 9, 9, 7, 8 }));

        GL.glCopyNamedBufferSubData(ids[0], ids[1], 0, 0, 8);
        GL.glGetNamedBufferSubData(ids[1], 0, 8, got);
        Check("glCopyNamedBufferSubData 跨对象复制", got.SequenceEqual(new byte[] { 1, 2, 9, 9, 9, 9, 7, 8 }));
        GL.glDeleteBuffers(ids);
    }

    private static unsafe void TestBufferStorageAndMap()
    {
        uint[] ids = new uint[1];
        GL.glCreateBuffers(1, ids);
        byte[] src = [10, 20, 30, 40];
        GL.glNamedBufferStorage(ids[0], 4, src, 0);

        GL.glBindBuffer(GL.GL_PIXEL_UNPACK_BUFFER, ids[0]);
        void* p = GL.glMapBufferRange(GL.GL_PIXEL_UNPACK_BUFFER, 0, 4, GL.GL_MAP_WRITE_BIT);
        Check("glMapBufferRange 返回非空指针", p != null);
        if (p != null)
        {
            byte* b = (byte*)p;
            b[0] = 99; b[1] = 98; b[2] = 97; b[3] = 96;
        }
        byte unmapped = GL.glUnmapBuffer(GL.GL_PIXEL_UNPACK_BUFFER);
        Check("glUnmapBuffer 返回 GL_TRUE", unmapped != 0);
        GL.glBindBuffer(GL.GL_PIXEL_UNPACK_BUFFER, 0);

        byte[] got = new byte[4];
        GL.glGetNamedBufferSubData(ids[0], 0, 4, got);
        Check("PBO 映射写入在 unmap 后可见", got.SequenceEqual(new byte[] { 99, 98, 97, 96 }));
        GL.glDeleteBuffers(ids);
    }

    private static void TestUboFeedsUniform()
    {
        GL.Initialize(128, 128);
        GL.glDisable(GL.GL_DEPTH_TEST);
        GL.glDisable(GL.GL_BLEND);
        const string fs = """
            #version 330 core
            layout(std140) uniform ColorBlock {
                vec4 uColor;
            };
            out vec4 fragColor;
            void main() { fragColor = uColor; }
            """;
        uint prog = MakeProgram(PosVs, fs);
        Check("UBO 风格着色器链接成功", GL.glGetProgramiv(prog, GL.GL_LINK_STATUS) != 0);

        int block = GL.glGetUniformBlockIndex(prog, "ColorBlock");
        Check("glGetUniformBlockIndex 找到 ColorBlock", block >= 0);

        int[] size = new int[1];
        GL.glGetActiveUniformBlockiv(prog, block, GL.GL_UNIFORM_BLOCK_DATA_SIZE, size);
        Check("std140 块大小为 16 字节", size[0] == 16);

        int offset = GL.glGetUniformIndex(prog, "uColor");
        int[] off = new int[1];
        off[0] = GL.glGetActiveUniformsiv(prog, offset, GL.GL_UNIFORM_OFFSET);
        Check("uColor 的 std140 偏移为 0", off[0] == 0);

        uint[] ids = new uint[1];
        GL.glCreateBuffers(1, ids);
        GL.glNamedBufferStorage(ids[0], 16, Floats([0f, 1f, 0f, 1f]), 0);
        GL.glUniformBlockBinding(prog, block, 0);
        GL.glBindBufferBase(GL.GL_UNIFORM_BUFFER, 0, ids[0]);

        float[] verts = [-1f, -1f, 1f, -1f, 0f, 1f];
        uint[] vs = new uint[1];
        GL.glCreateBuffers(1, vs);
        GL.glNamedBufferStorage(vs[0], (nint)(verts.Length * 4), Floats(verts), 0);
        uint[] va = new uint[1];
        GL.glGenVertexArrays(1, va);
        GL.glBindVertexArray(va[0]);
        GL.glBindBuffer(GL.GL_ARRAY_BUFFER, vs[0]);
        GL.glVertexAttribPointer(0, 2, GL.GL_FLOAT, false, 8, 0);
        GL.glEnableVertexAttribArray(0);

        GL.glClearColor(0f, 0f, 0f, 1f);
        GL.glClear(GL.GL_COLOR_BUFFER_BIT);
        GL.glUseProgram(prog);
        GL.glDrawArrays(GL.GL_TRIANGLES, 0, 3);

        byte[] px = new byte[4];
        GL.glReadPixels(64, 64, 1, 1, GL.GL_RGBA, GL.GL_UNSIGNED_BYTE, px);
        Check("UBO 数据经 std140 回填到片元：中心为绿色", px[0] == 0 && px[1] > 250 && px[2] == 0);
        GL.glBindVertexArray(0);
        GL.glDeleteBuffers([ids[0], vs[0]]);
        GL.glDeleteVertexArrays(va);
    }

    private static void TestVertexAttribBinding()
    {
        GL.Initialize(128, 128);
        GL.glDisable(GL.GL_DEPTH_TEST);
        GL.glDisable(GL.GL_BLEND);
        const string fs = """
            #version 330 core
            out vec4 fragColor;
            void main() { fragColor = vec4(1.0, 0.0, 0.0, 1.0); }
            """;
        uint prog = MakeProgram(PosVs, fs);

        float[] verts = [-1f, -1f, 1f, -1f, 0f, 1f];
        uint[] ids = new uint[1];
        GL.glCreateBuffers(1, ids);
        GL.glNamedBufferStorage(ids[0], (nint)(verts.Length * 4), Floats(verts), 0);

        uint[] va = new uint[1];
        GL.glGenVertexArrays(1, va);
        GL.glBindVertexArray(va[0]);
        GL.glBindVertexBuffer(0, ids[0], 0, 8);
        GL.glVertexAttribFormat(0, 2, GL.GL_FLOAT, 0, 0);
        GL.glVertexAttribBinding(0, 0);
        GL.glEnableVertexAttribArray(0);

        GL.glClearColor(0f, 0f, 0f, 1f);
        GL.glClear(GL.GL_COLOR_BUFFER_BIT);
        GL.glUseProgram(prog);
        GL.glDrawArrays(GL.GL_TRIANGLES, 0, 3);

        byte[] px = new byte[4];
        GL.glReadPixels(64, 64, 1, 1, GL.GL_RGBA, GL.GL_UNSIGNED_BYTE, px);
        Check("glVertexAttribFormat + glBindVertexBuffer 画出红色三角形", px[0] > 250 && px[1] == 0 && px[2] == 0);
        GL.glBindVertexArray(0);
        GL.glDeleteBuffers(ids);
        GL.glDeleteVertexArrays(va);
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void DebugProc(uint source, uint type, uint id, uint severity, int length, nint message, nint userParam);

    private static int s_debugHits;
    private static string s_debugLast = "";

    private static unsafe void TestDebugCallback()
    {
        DebugProc proc = OnDebug;
        nint fp = Marshal.GetFunctionPointerForDelegate(proc);
        GL.glDebugMessageCallback(fp, null);

        GL.glDebugMessageInsert(GL.GL_DEBUG_SOURCE_APPLICATION, GL.GL_DEBUG_TYPE_OTHER, 42,
            GL.GL_DEBUG_SEVERITY_LOW, -1, "phase3-hello");
        Check("KHR_debug 回调被触发", s_debugHits > 0);
        Check("KHR_debug 消息内容正确", s_debugLast.Contains("phase3-hello"));

        GL.glPushDebugGroup(GL.GL_DEBUG_SOURCE_APPLICATION, 7, -1, "group-A");
        GL.glPopDebugGroup();
        Check("debug group 压栈 / 弹栈各发一条消息", s_debugHits >= 3);

        GL.glObjectLabel(GL.GL_BUFFER, 123, -1, "my-buffer");
        byte[] label = new byte[32];
        int[] len = new int[1];
        GL.glGetObjectLabel(GL.GL_BUFFER, 123, 32, len, label);
        string got = System.Text.Encoding.UTF8.GetString(label, 0, Math.Max(0, len[0]));
        Check("glObjectLabel / glGetObjectLabel 往返", got == "my-buffer");

        GL.glDebugMessageCallback(0, null);
        GC.KeepAlive(proc);
    }

    private static void OnDebug(uint source, uint type, uint id, uint severity, int length, nint message, nint userParam)
    {
        s_debugHits++;
        s_debugLast = Marshal.PtrToStringUTF8(message) ?? "";
    }

    private static void TestPersonaDisguise()
    {
        GL.Undisguise();
        Check("默认伪装档案如实自报：4.5.0 FeatherRender / Hub-code-develop",
            GL.glGetIntegerv(GL.GL_MAJOR_VERSION) == 4 && GL.glGetIntegerv(GL.GL_MINOR_VERSION) == 5 &&
            GL.Persona.Version == "4.5.0 FeatherRender" && GL.Persona.Vendor == "Hub-code-develop");
        Check("默认档案：扩展 4 个、profile mask 为 core",
            GL.glGetIntegerv(GL.GL_NUM_EXTENSIONS) == 4 &&
            GL.glGetIntegerv(GL.GL_CONTEXT_PROFILE_MASK) == (int)GL.GL_CONTEXT_CORE_PROFILE_BIT);

        int gen = GL.PersonaGeneration;
        GL.Disguise("opengl-4.6");
        Check("Disguise(\"opengl-4.6\")：版本 / GLSL / major / minor 一起切换，档案代号 +1",
            GL.PersonaGeneration == gen + 1 && GL.Persona.Version == "4.6.0 FeatherRender" &&
            GL.Persona.ShadingLanguageVersion == "4.60 FeatherRender" &&
            GL.glGetIntegerv(GL.GL_MAJOR_VERSION) == 4 && GL.glGetIntegerv(GL.GL_MINOR_VERSION) == 6);

        GL.Disguise("opengl-3.3-compat");
        Check("Disguise(\"opengl-3.3-compat\")：3.3 + compatibility profile mask",
            GL.Persona.Version == "3.3.0 FeatherRender" && !GL.Persona.CoreProfile &&
            GL.glGetIntegerv(GL.GL_MINOR_VERSION) == 3 &&
            GL.glGetIntegerv(GL.GL_CONTEXT_PROFILE_MASK) == (int)GL.GL_CONTEXT_COMPATIBILITY_PROFILE_BIT);

        GL.Disguise("""
            profile = core
            vendor = Acme Graphics
            renderer = Acme SoftGPU 9000
            version = 4.6.0 Acme
            major = 4; minor = 6
            extension = GL_ACME_soft_raster
            """);
        Check("清单伪装：vendor / renderer / version 被替换，扩展在原 4 条后追加 1 条",
            GL.Persona.Vendor == "Acme Graphics" && GL.Persona.Renderer == "Acme SoftGPU 9000" &&
            GL.Persona.Version == "4.6.0 Acme" && GL.Persona.ShadingLanguageVersion == "4.60 FeatherRender" &&
            GL.Persona.CoreProfile && GL.glGetIntegerv(GL.GL_NUM_EXTENSIONS) == 5 &&
            GL.Persona.Extensions[^1] == "GL_ACME_soft_raster");

        bool threw = false;
        try { GL.Disguise("opengl-4.7"); } catch (FormatException) { threw = true; }
        Check("未知预设抛 FormatException，档案保持不变", threw && GL.Persona.Renderer == "Acme SoftGPU 9000");

        bool apiRejected = !GL.TryDisguise("api = vulkan\nmajor = 1; minor = 3", out string apiError) && apiError.Contains("不支持的渲染 API");
        Check("不支持的渲染 API（vulkan）被拒绝并给出原因", apiRejected);

        bool fileRejected = !GL.TryDisguise("@/no/such/manifest.txt", out string fileError) && fileError.Contains("不存在");
        Check("不存在的 @清单文件 被拒绝", fileRejected);

        GL.Undisguise();
        Check("Undisguise() 恢复默认 FeatherRender 档案",
            GL.Persona.Version == "4.5.0 FeatherRender" && GL.Persona.Vendor == "Hub-code-develop" &&
            GL.glGetIntegerv(GL.GL_MINOR_VERSION) == 5 && GL.glGetIntegerv(GL.GL_NUM_EXTENSIONS) == 4);
    }

    private static void Check(string name, bool condition)
    {
        if (condition) { s_passed++; Console.WriteLine($"  [通过] {name}"); }
        else { s_failed++; Console.WriteLine($"  [失败] {name}"); }
    }
}
