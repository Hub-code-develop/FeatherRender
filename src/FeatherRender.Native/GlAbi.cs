// SPDX-License-Identifier: MIT
using System.Runtime.InteropServices;

namespace FeatherRender.Native;

/// <summary>
/// C ABI → FeatherRender 托管实现 的适配层。
/// 这里的每个 <c>glXxx</c> 方法签名都与 gl.xml 的 C 声明逐类型对应（Span 换成裸指针），
/// 由 Generated/GlExports.g.cs 的 [UnmanagedCallersOnly] 入口直接转发；没写在这里的命令由生成器自动补 stub。
/// </summary>
public static unsafe partial class GlAbi
{
    // 真实 OpenGL 常量（FeatherRender.GL 里暂未收录的几个查询目标）
    private const uint GL_VENDOR = 0x1F00, GL_RENDERER = 0x1F01, GL_VERSION = 0x1F02, GL_EXTENSIONS = 0x1F03;
    private const uint GL_SHADING_LANGUAGE_VERSION = 0x8B8C, GL_SCISSOR_BOX = 0x0C10;
    private const uint GL_RED = 0x1903, GL_RGB = 0x1907, GL_RGBA = 0x1908, GL_RG = 0x8227;
    private const uint GL_UNSIGNED_BYTE = 0x1401, GL_UNSIGNED_SHORT = 0x1403, GL_FLOAT = 0x1406, GL_UNSIGNED_INT = 0x1405;

    private static bool s_initializedByHost;
    internal static void NoteInitialize(int width, int height) => s_initializedByHost = true;

    private static string Utf8(byte* p, int len = -1)
    {
        if (p == null) return "";
        return len < 0 ? (Marshal.PtrToStringUTF8((nint)p) ?? "") : (Marshal.PtrToStringUTF8((nint)p, len) ?? "");
    }

    // ------------------------------------------------------------ 初始化 / 错误 / 状态

    public static uint glGetError() => GL.glGetError();
    public static void glEnable(uint cap) => GL.glEnable(cap);
    public static void glDisable(uint cap) => GL.glDisable(cap);
    public static byte glIsEnabled(uint cap) => (byte)(GL.glIsEnabled(cap) ? 1 : 0);
    public static void glViewport(int x, int y, int width, int height) => GL.glViewport(x, y, width, height);
    public static void glScissor(int x, int y, int width, int height) => GL.glScissor(x, y, width, height);
    public static void glClearColor(float r, float g, float b, float a) => GL.glClearColor(r, g, b, a);
    public static void glClearDepth(double depth) => GL.glClearDepth(depth);
    public static void glClearStencil(int s) => GL.glClearStencil(s);
    public static void glColorMask(byte r, byte g, byte b, byte a) => GL.glColorMask(r != 0, g != 0, b != 0, a != 0);
    public static void glDepthMask(byte flag) => GL.glDepthMask(flag != 0);
    public static void glDepthFunc(uint func) => GL.glDepthFunc(func);
    public static void glDepthRange(double n, double f) => GL.glDepthRange(n, f);
    public static void glCullFace(uint mode) => GL.glCullFace(mode);
    public static void glFrontFace(uint mode) => GL.glFrontFace(mode);
    public static void glBlendFunc(uint sfactor, uint dfactor) => GL.glBlendFunc(sfactor, dfactor);
    public static void glBlendFuncSeparate(uint sfactorRGB, uint dfactorRGB, uint sfactorAlpha, uint dfactorAlpha)
        => GL.glBlendFuncSeparate(sfactorRGB, dfactorRGB, sfactorAlpha, dfactorAlpha);
    public static void glBlendEquation(uint mode) => GL.glBlendEquation(mode);
    public static void glFinish() => GL.glFinish();
    public static void glFlush() => GL.glFlush();
    public static void glPixelStorei(uint pname, int param) => GL.glPixelStorei(pname, param);
    public static void glClear(uint mask) => GL.glClear(mask);

    public static void glGetIntegerv(uint pname, int* data)
    {
        if (data == null) return;
        Span<int> tmp = stackalloc int[4];
        tmp.Clear();
        GL.glGetIntegerv(pname, tmp);
        int n = pname is GL.GL_VIEWPORT or GL_SCISSOR_BOX ? 4 : 1;
        for (int i = 0; i < n; i++) data[i] = tmp[i];
    }

    public static void glGetFloatv(uint pname, float* data)
    {
        if (data == null) return;
        Span<float> tmp = stackalloc float[4];
        tmp.Clear();
        GL.glGetFloatv(pname, tmp);
        int n = pname == GL.GL_COLOR_CLEAR_VALUE ? 4 : 1;
        for (int i = 0; i < n; i++) data[i] = tmp[i];
    }

    private static readonly Dictionary<(uint Name, uint Sub, int Gen), nint> s_stringCache = new();

    /// <summary>按 (名字, 扩展序号, 档案代号) 缓存 UTF-8 字符串；档案切换后旧指针保持有效、新指针指向新身份。</summary>
    private static byte* PersonaString(uint name, uint sub, string value)
    {
        var key = (name, sub, GL.PersonaGeneration);
        lock (s_stringCache)
        {
            if (!s_stringCache.TryGetValue(key, out nint p))
            {
                p = Marshal.StringToHGlobalAnsi(value);
                s_stringCache[key] = p;
            }
            return (byte*)p;
        }
    }

    public static byte* glGetString(uint name)
    {
        RendererProfile p = GL.Persona;
        return name switch
        {
            GL_VENDOR => PersonaString(name, 0, p.Vendor),
            GL_RENDERER => PersonaString(name, 0, p.Renderer),
            GL_VERSION => PersonaString(name, 0, p.Version),
            GL_SHADING_LANGUAGE_VERSION => PersonaString(name, 0, p.ShadingLanguageVersion),
            GL_EXTENSIONS => PersonaString(name, 0, string.Join(' ', p.Extensions)),
            _ => null,
        };
    }

    public static byte* glGetStringi(uint name, uint index)
    {
        if (name != GL_EXTENSIONS) return null;
        string[] exts = GL.Persona.Extensions;
        if (index >= exts.Length) return null;
        return PersonaString(name, index + 1, exts[index]);
    }

    // ------------------------------------------------------------ Buffer

    public static void glGenBuffers(int n, uint* buffers) => GL.glGenBuffers(n, new Span<uint>(buffers, n));
    public static void glDeleteBuffers(int n, uint* buffers) => GL.glDeleteBuffers(new ReadOnlySpan<uint>(buffers, n));
    public static void glBindBuffer(uint target, uint buffer) => GL.glBindBuffer(target, buffer);

    public static void glBufferData(uint target, nint size, void* data, uint usage)
        => GL.glBufferData(target, size, data == null ? ReadOnlySpan<byte>.Empty : new ReadOnlySpan<byte>(data, checked((int)size)), usage);

    public static void glBufferSubData(uint target, nint offset, nint size, void* data)
        => GL.glBufferSubData(target, offset, size, new ReadOnlySpan<byte>(data, checked((int)size)));

    public static void glGetBufferSubData(uint target, nint offset, nint size, void* data)
        => GL.glGetBufferSubData(target, offset, size, new Span<byte>(data, checked((int)size)));

    public static void glCopyBufferSubData(uint readTarget, uint writeTarget, nint readOffset, nint writeOffset, nint size)
        => GL.glCopyBufferSubData(readTarget, writeTarget, readOffset, writeOffset, size);

    // ------------------------------------------------------------ VAO

    public static void glGenVertexArrays(int n, uint* arrays) => GL.glGenVertexArrays(n, new Span<uint>(arrays, n));
    public static void glDeleteVertexArrays(int n, uint* arrays) => GL.glDeleteVertexArrays(new ReadOnlySpan<uint>(arrays, n));
    public static void glBindVertexArray(uint array) => GL.glBindVertexArray(array);
    public static void glEnableVertexAttribArray(uint index) => GL.glEnableVertexAttribArray(index);
    public static void glDisableVertexAttribArray(uint index) => GL.glDisableVertexAttribArray(index);

    public static void glVertexAttribPointer(uint index, int size, uint type, byte normalized, int stride, void* pointer)
        => GL.glVertexAttribPointer(index, size, type, normalized != 0, stride, (nint)pointer);

    public static void glVertexAttribIPointer(uint index, int size, uint type, int stride, void* pointer)
        => GL.glVertexAttribIPointer(index, size, type, stride, (nint)pointer);

    public static void glVertexAttribDivisor(uint index, uint divisor) => GL.glVertexAttribDivisor(index, divisor);

    // ------------------------------------------------------------ Texture

    public static void glGenTextures(int n, uint* textures) => GL.glGenTextures(n, new Span<uint>(textures, n));
    public static void glDeleteTextures(int n, uint* textures) => GL.glDeleteTextures(new ReadOnlySpan<uint>(textures, n));
    public static void glActiveTexture(uint texture) => GL.glActiveTexture(texture);
    public static void glBindTexture(uint target, uint texture) => GL.glBindTexture(target, texture);

    private static int ImageBytes(int width, int height, uint format, uint type)
    {
        int channels = format switch { GL_RED => 1, GL_RG => 2, GL_RGB => 3, GL_RGBA => 4, _ => 0 };
        int bpp = type switch { GL_UNSIGNED_BYTE => 1, GL_UNSIGNED_SHORT => 2, GL_FLOAT => 4, GL_UNSIGNED_INT => 4, _ => 0 };
        if (channels == 0 || bpp == 0 || width <= 0 || height <= 0) return 0;
        // 依据 GL_UNPACK_* 像素存储状态估算从基址到最后一个被读像素的字节数（行跨距含 ROW_LENGTH 与 ALIGNMENT，另加 SKIP_ROWS/SKIP_PIXELS 偏移）
        int elem = channels * bpp;
        int rowLen = GL.UnpackRowLength > 0 ? GL.UnpackRowLength : width;
        int align = GL.UnpackAlignment is >= 1 and <= 8 ? GL.UnpackAlignment : 4;
        long rowStride = ((long)rowLen * elem + align - 1) / align * align;
        long bytes = (long)(GL.UnpackSkipRows + height - 1) * rowStride + (long)(GL.UnpackSkipPixels + width) * elem;
        return bytes > int.MaxValue ? 0 : (int)bytes;
    }

    public static void glTexImage2D(uint target, int level, int internalformat, int width, int height, int border, uint format, uint type, void* pixels)
    {
        int bytes = ImageBytes(width, height, format, type);
        ReadOnlySpan<byte> span = (pixels == null || bytes == 0) ? ReadOnlySpan<byte>.Empty : new ReadOnlySpan<byte>(pixels, bytes);
        GL.glTexImage2D(target, level, internalformat, width, height, border, format, type, span);
    }

    public static void glTexSubImage2D(uint target, int level, int xoffset, int yoffset, int width, int height, uint format, uint type, void* pixels)
    {
        int bytes = ImageBytes(width, height, format, type);
        ReadOnlySpan<byte> span = (pixels == null || bytes == 0) ? ReadOnlySpan<byte>.Empty : new ReadOnlySpan<byte>(pixels, bytes);
        GL.glTexSubImage2D(target, level, xoffset, yoffset, width, height, format, type, span);
    }

    public static void glTexStorage2D(uint target, int levels, uint internalformat, int width, int height)
        => GL.glTexStorage2D(target, levels, internalformat, width, height);
    public static void glTexParameteri(uint target, uint pname, int param) => GL.glTexParameteri(target, pname, param);
    public static void glGenerateMipmap(uint target) => GL.glGenerateMipmap(target);
    public static void glGetTexImage(uint target, int level, uint format, uint type, void* pixels) { StubStats.Record("glGetTexImage"); }

    // ------------------------------------------------------------ Renderbuffer / Framebuffer

    public static void glGenRenderbuffers(int n, uint* renderbuffers) => GL.glGenRenderbuffers(n, new Span<uint>(renderbuffers, n));
    public static void glDeleteRenderbuffers(int n, uint* renderbuffers) => GL.glDeleteRenderbuffers(new ReadOnlySpan<uint>(renderbuffers, n));
    public static void glBindRenderbuffer(uint target, uint renderbuffer) => GL.glBindRenderbuffer(target, renderbuffer);
    public static void glRenderbufferStorage(uint target, uint internalformat, int width, int height) => GL.glRenderbufferStorage(target, internalformat, width, height);
    public static void glGenFramebuffers(int n, uint* framebuffers) => GL.glGenFramebuffers(n, new Span<uint>(framebuffers, n));
    public static void glDeleteFramebuffers(int n, uint* framebuffers) => GL.glDeleteFramebuffers(new ReadOnlySpan<uint>(framebuffers, n));
    public static void glBindFramebuffer(uint target, uint framebuffer) => GL.glBindFramebuffer(target, framebuffer);
    public static void glFramebufferTexture2D(uint target, uint attachment, uint textarget, uint texture, int level)
        => GL.glFramebufferTexture2D(target, attachment, textarget, texture, level);
    public static void glFramebufferRenderbuffer(uint target, uint attachment, uint renderbuffertarget, uint renderbuffer)
        => GL.glFramebufferRenderbuffer(target, attachment, renderbuffertarget, renderbuffer);
    public static uint glCheckFramebufferStatus(uint target) => GL.glCheckFramebufferStatus(target);

    // ------------------------------------------------------------ 绘制 / 回读

    public static void glDrawArrays(uint mode, int first, int count) => GL.glDrawArrays(mode, first, count);
    public static void glDrawArraysInstanced(uint mode, int first, int count, int instancecount) => GL.glDrawArraysInstanced(mode, first, count, instancecount);
    public static void glDrawElements(uint mode, int count, uint type, void* indices) => GL.glDrawElements(mode, count, type, (nint)indices);
    public static void glDrawElementsInstanced(uint mode, int count, uint type, void* indices, int instancecount)
        => GL.glDrawElementsInstanced(mode, count, type, (nint)indices, instancecount);
    public static void glDrawRangeElements(uint mode, uint start, uint end, int count, uint type, void* indices)
        => GL.glDrawRangeElements(mode, start, end, count, type, (nint)indices);

    public static void glReadPixels(int x, int y, int width, int height, uint format, uint type, void* pixels)
    {
        if (format == GL_RGBA && type == GL_UNSIGNED_BYTE && pixels != null && width >= 0 && height >= 0)
            GL.glReadPixels(x, y, width, height, format, type, new Span<byte>(pixels, checked(width * height * 4)));
        else
            GL.glReadPixels(x, y, width, height, format, type, Span<byte>.Empty);
    }

    // ------------------------------------------------------------ Shader / Program

    public static uint glCreateShader(uint type) => GL.glCreateShader(type);
    public static void glCompileShader(uint shader) => GL.glCompileShader(shader);
    public static void glDeleteShader(uint shader) => GL.glDeleteShader(shader);

    public static void glShaderSource(uint shader, int count, byte** strings, int* length)
    {
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < count && strings != null; i++)
        {
            byte* s = strings[i];
            if (s == null) continue;
            sb.Append(length != null && length[i] >= 0 ? Utf8(s, length[i]) : Utf8(s));
        }
        GL.glShaderSource(shader, sb.ToString());
    }

    public static void glGetShaderiv(uint shader, uint pname, int* @params)
    {
        if (@params != null) *@params = GL.glGetShaderiv(shader, pname);
    }

    public static void glGetShaderInfoLog(uint shader, int bufSize, int* length, byte* infoLog)
    {
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(GL.glGetShaderInfoLog(shader));
        int n = infoLog == null || bufSize <= 0 ? 0 : Math.Min(bytes.Length, bufSize - 1);
        if (infoLog != null && bufSize > 0)
        {
            for (int i = 0; i < n; i++) infoLog[i] = bytes[i];
            infoLog[n] = 0;
        }
        if (length != null) *length = n;
    }

    public static uint glCreateProgram() => GL.glCreateProgram();
    public static void glAttachShader(uint program, uint shader) => GL.glAttachShader(program, shader);
    public static void glDetachShader(uint program, uint shader) => GL.glDetachShader(program, shader);
    public static void glLinkProgram(uint program) => GL.glLinkProgram(program);
    public static void glDeleteProgram(uint program) => GL.glDeleteProgram(program);
    public static void glUseProgram(uint program) => GL.glUseProgram(program);
    public static void glValidateProgram(uint program) => GL.glValidateProgram(program);

    public static void glBindAttribLocation(uint program, uint index, byte* name) => GL.glBindAttribLocation(program, index, Utf8(name));
    public static int glGetAttribLocation(uint program, byte* name) => GL.glGetAttribLocation(program, Utf8(name));
    public static int glGetUniformLocation(uint program, byte* name) => GL.glGetUniformLocation(program, Utf8(name));

    public static void glGetProgramiv(uint program, uint pname, int* @params)
    {
        if (@params != null) *@params = GL.glGetProgramiv(program, pname);
    }

    public static void glGetProgramInfoLog(uint program, int bufSize, int* length, byte* infoLog)
    {
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(GL.glGetProgramInfoLog(program));
        int n = infoLog == null || bufSize <= 0 ? 0 : Math.Min(bytes.Length, bufSize - 1);
        if (infoLog != null && bufSize > 0)
        {
            for (int i = 0; i < n; i++) infoLog[i] = bytes[i];
            infoLog[n] = 0;
        }
        if (length != null) *length = n;
    }

    // ------------------------------------------------------------ Uniform

    public static void glUniform1f(int location, float v0) => GL.glUniform1f(location, v0);
    public static void glUniform2f(int location, float v0, float v1) => GL.glUniform2f(location, v0, v1);
    public static void glUniform3f(int location, float v0, float v1, float v2) => GL.glUniform3f(location, v0, v1, v2);
    public static void glUniform4f(int location, float v0, float v1, float v2, float v3) => GL.glUniform4f(location, v0, v1, v2, v3);
    public static void glUniform1i(int location, int v0) => GL.glUniform1i(location, v0);
    public static void glUniform2i(int location, int v0, int v1) => GL.glUniform2i(location, v0, v1);
    public static void glUniform3i(int location, int v0, int v1, int v2) => GL.glUniform3i(location, v0, v1, v2);
    public static void glUniform4i(int location, int v0, int v1, int v2, int v3) => GL.glUniform4i(location, v0, v1, v2, v3);

    public static void glUniform1fv(int location, int count, float* value) => GL.glUniform1fv(location, new ReadOnlySpan<float>(value, count));
    public static void glUniform2fv(int location, int count, float* value) => GL.glUniform2fv(location, new ReadOnlySpan<float>(value, count * 2));
    public static void glUniform3fv(int location, int count, float* value) => GL.glUniform3fv(location, new ReadOnlySpan<float>(value, count * 3));
    public static void glUniform4fv(int location, int count, float* value) => GL.glUniform4fv(location, new ReadOnlySpan<float>(value, count * 4));
    public static void glUniform1iv(int location, int count, int* value) => GL.glUniform1iv(location, new ReadOnlySpan<int>(value, count));
    public static void glUniform2iv(int location, int count, int* value) => GL.glUniform2iv(location, new ReadOnlySpan<int>(value, count * 2));
    public static void glUniform3iv(int location, int count, int* value) => GL.glUniform3iv(location, new ReadOnlySpan<int>(value, count * 3));
    public static void glUniform4iv(int location, int count, int* value) => GL.glUniform4iv(location, new ReadOnlySpan<int>(value, count * 4));

    public static void glUniformMatrix2fv(int location, int count, byte transpose, float* value)
        => GL.glUniformMatrix2fv(location, count, transpose != 0, new ReadOnlySpan<float>(value, count * 4));
    public static void glUniformMatrix3fv(int location, int count, byte transpose, float* value)
        => GL.glUniformMatrix3fv(location, count, transpose != 0, new ReadOnlySpan<float>(value, count * 9));
    public static void glUniformMatrix4fv(int location, int count, byte transpose, float* value)
        => GL.glUniformMatrix4fv(location, count, transpose != 0, new ReadOnlySpan<float>(value, count * 16));
}
