// SPDX-License-Identifier: MIT
using System.Runtime.InteropServices;

namespace FeatherRender.Glfw;

/// <summary>
/// 非标准扩展入口（标准 GLFW 没有）：给测试 / 自动化 / 宿主用的帧读取与输入注入。
/// 真实 GLFW 没有这些函数，宿主只按需调用。
/// </summary>
public static unsafe class FrGlfwExtras
{
    static nint s_backendPtr, s_emptyPtr;

    [UnmanagedCallersOnly(EntryPoint = "fr_glfw_stub_count")]
    public static int StubCount() => GlfwApi.StubCount;

    /// <summary>当前窗口后端："cocoa" 或 "headless"（静态存储，不要释放）。</summary>
    [UnmanagedCallersOnly(EntryPoint = "fr_glfw_backend")]
    public static byte* Backend()
    {
        if (s_backendPtr == 0) s_backendPtr = Marshal.StringToHGlobalAnsi(GlfwApi.Backend);
        return (byte*)s_backendPtr;
    }

    /// <summary>已呈现的帧数。</summary>
    [UnmanagedCallersOnly(EntryPoint = "fr_glfw_frame_count")]
    public static int FrameCount() => GlfwApi.FrameCount;

    /// <summary>最近一次呈现的帧尺寸（像素）。</summary>
    [UnmanagedCallersOnly(EntryPoint = "fr_glfw_frame_size")]
    public static void FrameSize(int* width, int* height)
    {
        if (width != null) *width = GlfwApi.LastFrameW;
        if (height != null) *height = GlfwApi.LastFrameH;
    }

    /// <summary>拷贝最近一次呈现的帧（自上而下 RGBA8）到 dst，返回拷贝字节数；还没有帧时返回 0。</summary>
    [UnmanagedCallersOnly(EntryPoint = "fr_glfw_read_frame")]
    public static int ReadFrame(byte* dst, int capacity)
    {
        var f = GlfwApi.LastFrame;
        if (f is null || dst == null) return 0;
        int n = Math.Min(capacity, f.Length);
        Marshal.Copy(f, 0, (nint)dst, n);
        return n;
    }

    /// <summary>注入键盘事件（GLFW 键码 / 动作 / 修饰键），触发当前窗口的 key / char 回调。</summary>
    [UnmanagedCallersOnly(EntryPoint = "fr_glfw_key_event")]
    public static void KeyEvent(nint window, int key, int scancode, int action, int mods)
    {
        var w = GlfwApi.W(window) ?? GlfwApi.CurrentWindow;
        if (w != null) GlfwApi.InjectKey(w, key, scancode, action, mods);
    }

    /// <summary>注入鼠标按键事件。</summary>
    [UnmanagedCallersOnly(EntryPoint = "fr_glfw_mouse_button")]
    public static void MouseButton(nint window, int button, int action, int mods)
    {
        var w = GlfwApi.W(window) ?? GlfwApi.CurrentWindow;
        if (w != null) GlfwApi.InjectMouseButton(w, button, action, mods);
    }

    /// <summary>注入光标位置（invoke=1 时触发 cursorPos 回调）。</summary>
    [UnmanagedCallersOnly(EntryPoint = "fr_glfw_cursor_pos")]
    public static void CursorPos(nint window, double x, double y, int invoke)
    {
        var w = GlfwApi.W(window) ?? GlfwApi.CurrentWindow;
        if (w != null) GlfwApi.InjectCursorPos(w, x, y, invoke != 0);
    }

    /// <summary>注入滚轮事件。</summary>
    [UnmanagedCallersOnly(EntryPoint = "fr_glfw_scroll")]
    public static void Scroll(nint window, double dx, double dy)
    {
        var w = GlfwApi.W(window) ?? GlfwApi.CurrentWindow;
        if (w != null) GlfwApi.InjectScroll(w, dx, dy);
    }
}
