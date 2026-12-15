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

    /// <summary>身份标记：返回伪装的 GL 版本字符串（静态存储，调用方不要释放）。</summary>
    [UnmanagedCallersOnly(EntryPoint = "fr_gl_identity")]
    public static byte* Identity()
    {
        if (s_identity == 0) s_identity = Marshal.StringToHGlobalAnsi("FeatherRender");
        return (byte*)s_identity;
    }

    private static nint s_identity;
}
