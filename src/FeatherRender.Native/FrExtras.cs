// SPDX-License-Identifier: MIT
using System.Runtime.InteropServices;

namespace FeatherRender.Native;

/// <summary>
/// 伪装成 OpenGL 的非标准扩展入口：真实 OpenGL 没有这些函数，由宿主（假的 GLFW / 测试程序）调用。
/// </summary>
public static unsafe class FrExtras
{
    /// <summary>初始化 FeatherRender 软件上下文并指定默认帧缓冲尺寸（相当于创建一个 w×h 的窗口表面）。</summary>
    [UnmanagedCallersOnly(EntryPoint = "fr_gl_initialize")]
    public static void Initialize(int width, int height)
    {
        GL.Initialize(width, height);
        GlAbi.NoteInitialize(width, height);
    }

    /// <summary>身份标记：返回当前伪装档案名（静态存储，调用方不要释放）。</summary>
    [UnmanagedCallersOnly(EntryPoint = "fr_gl_identity")]
    public static byte* Identity()
    {
        if (s_identity == 0) s_identity = Marshal.StringToHGlobalAnsi("FeatherRender");
        return (byte*)s_identity;
    }

    private static nint s_identity;
    private static nint s_lastError;
    private static readonly Dictionary<int, nint> s_personaStrings = new();

    /// <summary>
    /// 让 FeatherRender 伪装成目标渲染器（任意语言的调用者都通过这个 C 入口声明）：
    /// <paramref name="target"/> 是预设名（如 "opengl-4.6"）、key=value 清单文本，或 "@清单文件路径"。
    /// 返回 0 成功；-1 失败（原因写入 stderr，也可用 <c>fr_gl_disguise_error()</c> 取）。
    /// 也可以不调用本函数，改用环境变量 <c>FR_RENDERER</c> 达到同样效果。
    /// </summary>
    [UnmanagedCallersOnly(EntryPoint = "fr_gl_disguise")]
    public static int Disguise(byte* target)
    {
        string text = target == null ? "" : (Marshal.PtrToStringUTF8((nint)target) ?? "");
        if (GL.TryDisguise(text, out string error)) return 0;
        Console.Error.WriteLine($"[FeatherRender] fr_gl_disguise 失败：{error}");
        if (s_lastError != 0) Marshal.FreeHGlobal(s_lastError);
        s_lastError = Marshal.StringToHGlobalAnsi(error);
        return -1;
    }

    /// <summary>上一次 fr_gl_disguise 失败的原因（静态存储，调用方不要释放）。</summary>
    [UnmanagedCallersOnly(EntryPoint = "fr_gl_disguise_error")]
    public static byte* DisguiseError()
    {
        if (s_lastError == 0) s_lastError = Marshal.StringToHGlobalAnsi("");
        return (byte*)s_lastError;
    }

    /// <summary>当前伪装档案的一行摘要（如 "opengl 4.6 (core) | ... | ... | 4.6.0 ..."），静态存储。</summary>
    [UnmanagedCallersOnly(EntryPoint = "fr_gl_persona")]
    public static byte* Persona()
    {
        int gen = GL.PersonaGeneration;
        lock (s_personaStrings)
        {
            if (!s_personaStrings.TryGetValue(gen, out nint p))
            {
                p = Marshal.StringToHGlobalAnsi(GL.Persona.Describe());
                s_personaStrings[gen] = p;
            }
            return (byte*)p;
        }
    }
}
