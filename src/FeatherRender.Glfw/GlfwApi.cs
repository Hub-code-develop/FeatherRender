// SPDX-License-Identifier: MIT
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace FeatherRender.Glfw;

/// <summary>GLFW 窗口状态（句柄 = 指向它的 GCHandle 指针）。</summary>
internal sealed class WindowState
{
    public GCHandle SelfGc;
    public nint Handle;

    // 窗口尺寸（GLFW 坐标）与帧缓冲尺寸（受 FR_GLFW_SCALE 缩放，真正给 FeatherRender 渲染的像素数）
    public int Width, Height;
    public int FbWidth, FbHeight;

    public string Title = "";
    public bool ShouldClose, Visible, Iconified, Maximized, Focused = true, Hovered;
    public bool Resizable = true, Decorated = true, Floating, AutoIconify = true, CenterCursor = true;
    public bool Transparent, FocusOnShow = true, MousePassthrough, ScaleToMonitor;
    public int Opacity = 1; // 0..1 存整数百分比仅作记录
    public int WinX, WinY;
    public double CursorX, CursorY;
    public nint UserPointer;
    public nint Monitor;
    public nint Cursor;
    public int CursorMode = 0x34001; // GLFW_CURSOR_NORMAL
    public int StickyKeys, StickyMouseButtons, LockKeyMods, RawMouseMotion;
    public bool CloseNotified;

    public readonly byte[] Keys = new byte[512];
    public readonly byte[] MouseButtons = new byte[8];
    public double ScrollX, ScrollY;

    // 创建时的窗口 hints（上下文版本、profile 等）
    public readonly Dictionary<int, int> Hints = new();
    public readonly Dictionary<int, string> StringHints = new();

    // 回调指针（GLFWxxxfun）
    public nint CbWindowPos, CbWindowSize, CbWindowClose, CbWindowRefresh, CbWindowFocus, CbWindowIconify;
    public nint CbWindowMaximize, CbFramebufferSize, CbWindowContentScale, CbKey, CbChar, CbCharMods;
    public nint CbMouseButton, CbCursorPos, CbCursorEnter, CbScroll, CbDrop;

    // Cocoa 后端
    public nint CocoaWindow, CocoaView, CocoaLayer, CocoaPixels;
    public int CocoaW, CocoaH;
    public bool CocoaShown;
}

/// <summary>
/// 假 GLFW：标准 GLFW 3.4 C ABI 的托管实现，窗口 / 上下文 / 事件 / 输入归它管，
/// 真正的像素由 FeatherRender 软件光栅器画进默认帧缓冲，<c>glfwSwapBuffers</c> 时呈现（Cocoa 窗口或内存帧）。
/// <c>glfwGetProcAddress</c> 返回同目录 libGL（FeatherRender.Native 导出层）的地址，LWJGL / 任意调用方由此拿到全部 GL 入口。
/// </summary>
public static unsafe partial class GlfwApi
{
    // ---------------------------------------------------------------- 错误码
    const int GLFW_NOT_INITIALIZED = 0x0001000D;
    const int GLFW_INVALID_ENUM = 0x00010002;
    const int GLFW_INVALID_VALUE = 0x00010004;
    const int GLFW_OUT_OF_MEMORY = 0x00010005;
    const int GLFW_PLATFORM_ERROR = 0x00010008;
    const int GLFW_INVALID_OP = 0x0001000B;
    const int GLFW_NO_WINDOW_CONTEXT = 0x0001000A;
    const int GLFW_OPENGL_DEBUG_CONTEXT = 0x00022007;

    // ---------------------------------------------------------------- 统计 / 日志
    public static int StubCount;
    private static readonly HashSet<string> s_stubSeen = new();

    /// <summary>未实现的 GLFW 入口被调用时记账（生成的 stub 会调它）。</summary>
    public static void NoteStub(string name)
    {
        StubCount++;
        lock (s_stubSeen)
        {
            if (s_stubSeen.Add(name))
                Console.Error.WriteLine($"[FeatherRender.GLFW] 未实现入口（stub）：{name}");
        }
    }

    // ---------------------------------------------------------------- 全局状态
    static bool s_inited;
    static string s_backend = "headless";
    static readonly Stopwatch s_clock = new();
    static double s_timeOffset;
    static double s_initWall;

    static readonly List<WindowState> s_windows = new();
    static WindowState? s_current;
    static nint s_errorCallback;
    static nint s_errorCallbackOld;
    static nint s_monitorCallback;
    static int s_lastError;
    static string s_lastErrorDesc = "";
    static nint s_lastErrorDescPtr;
    static nint s_emptyString;

    static readonly Dictionary<int, int> s_hints = new();
    static readonly Dictionary<int, string> s_stringHints = new();

    static int s_frameCount;
    static byte[]? s_frameScratch;
    static byte[]? s_lastFrame;
    static int s_lastFrameW, s_lastFrameH;

    static float s_scale = 1f;
    static int s_swapInterval;
    static string s_clipboard = "";
    static nint s_clipboardPtr;
    static int s_scaleToMonitor;
    static int s_quitFrames = -1;
    static double s_quitSeconds = -1;
    static double s_quitAt = -1;
    static bool s_autoQuitReported;

    static readonly HashSet<int> s_dumpFrames = new();
    static int s_dumpEvery;
    static string? s_dumpDir;
    static readonly HashSet<int> s_dumped = new();

    static nint s_monitorArray;
    static nint s_videoModePtr;
    static nint s_gammaRampPtr;
    static nint s_gammaR, s_gammaG, s_gammaB;
    static nint s_monitorUserPointer;
    static readonly Dictionary<int, nint> s_joystickUserPointers = new();
    static readonly Dictionary<string, nint> s_cStrings = new();
    static readonly Dictionary<string, nint> s_glCache = new();
    static nint s_glLib;
    static bool s_glLibTried;

    const nint MonitorHandle = 0x4D4F4E00; // 虚拟主显示器
    const nint CursorBase = 0x43555200;    // 标准光标句柄基址

    // ---------------------------------------------------------------- 环境变量
    static float EnvFloat(string name, float def)
    {
        string? s = Environment.GetEnvironmentVariable(name);
        return float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) && v > 0 ? v : def;
    }

    static int EnvInt(string name, int def)
    {
        string? s = Environment.GetEnvironmentVariable(name);
        return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : def;
    }

    static double EnvDouble(string name, double def)
    {
        string? s = Environment.GetEnvironmentVariable(name);
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && v > 0 ? v : def;
    }

    static string SelfPath()
    {
        // 用带 [UnmanagedCallersOnly] 的锚点函数地址 + dladdr 找本动态库路径
        try
        {
            nint addr = (nint)(delegate* unmanaged[Cdecl]<int>)&FrGlfwAnchor;
            if (dladdr(addr, out DlInfo info) != 0 && info.dli_fname != 0)
                return Marshal.PtrToStringUTF8(info.dli_fname) ?? "";
        }
        catch { }
        return "";
    }

    /// <summary>本库的定位锚点（不供外部调用，仅供 dladdr 取自身路径）。</summary>
    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    static int FrGlfwAnchor() => 1;

    [StructLayout(LayoutKind.Sequential)]
    struct DlInfo { public nint dli_fname, dli_fbase, dli_sname, dli_saddr; }

    [DllImport("libSystem.B.dylib")]
    static extern int dladdr(nint addr, out DlInfo info);

    // ---------------------------------------------------------------- 字符串 / 错误
    static nint CString(string s)
    {
        if (s.Length == 0)
        {
            if (s_emptyString == 0) s_emptyString = Marshal.StringToHGlobalAnsi("");
            return s_emptyString;
        }
        lock (s_cStrings)
        {
            if (!s_cStrings.TryGetValue(s, out nint p))
            {
                p = Marshal.StringToHGlobalAnsi(s);
                s_cStrings[s] = p;
            }
            return p;
        }
    }

    static string Str(byte* p) => p == null ? "" : (Marshal.PtrToStringUTF8((nint)p) ?? "");

    static int Fail(int code, string desc)
    {
        s_lastError = code;
        s_lastErrorDesc = desc;
        if (s_errorCallback != 0)
        {
            nint d = CString(desc);
            ((delegate* unmanaged[Cdecl]<int, byte*, void>)s_errorCallback)(code, (byte*)d);
        }
        return 0;
    }

    // ---------------------------------------------------------------- 回调转发
    static nint Swap(nint slot, ref nint field) { nint old = field; field = slot; return old; }

    // ================================================================ GLFW 入口

    public static int glfwInit()
    {
        if (s_inited) return 1;
        s_clock.Restart();
        s_timeOffset = 0;
        s_initWall = Environment.TickCount64 / 1000.0;
        s_scale = EnvFloat("FR_GLFW_SCALE", 1f);

        string? b = Environment.GetEnvironmentVariable("FR_GLFW_BACKEND");
        if (string.IsNullOrEmpty(b) || b == "auto")
            b = Environment.GetEnvironmentVariable("FR_GLFW_HEADLESS") == "1"
                ? "headless"
                : "sdl"; // 默认走 SDL2 软件后端（跨平台可交互）；不可用时自动降级 headless
        // sdl：跨平台、可交互、零 OGL（software renderer）。加载失败自动落回 headless。
        // cocoa：保留作历史后端（单平台、仅呈现不交互），仅在显式指定时启用。
        s_backend = b switch
        {
            "sdl" when GlfwSdl.TryInit() => "sdl",
            "cocoa" when OperatingSystem.IsMacOS() && GlfwCocoa.TryInit() => "cocoa",
            _ => "headless",
        };

        // 虚拟显示器 / 视频模式 / 伽马表
        s_monitorArray = Marshal.AllocHGlobal(nint.Size);
        Marshal.WriteIntPtr(s_monitorArray, MonitorHandle);
        s_videoModePtr = Marshal.AllocHGlobal(24);
        Marshal.WriteInt32(s_videoModePtr, 0, 2560);  // width
        Marshal.WriteInt32(s_videoModePtr, 4, 1440);  // height
        Marshal.WriteInt32(s_videoModePtr, 8, 8);     // redBits
        Marshal.WriteInt32(s_videoModePtr, 12, 8);    // greenBits
        Marshal.WriteInt32(s_videoModePtr, 16, 8);    // blueBits
        Marshal.WriteInt32(s_videoModePtr, 20, 60);   // refreshRate
        s_gammaR = Marshal.AllocHGlobal(256 * 2);
        s_gammaG = Marshal.AllocHGlobal(256 * 2);
        s_gammaB = Marshal.AllocHGlobal(256 * 2);
        for (int i = 0; i < 256; i++)
        {
            ushort v = (ushort)(i * 257);
            Marshal.WriteInt16(s_gammaR, i * 2, (short)v);
            Marshal.WriteInt16(s_gammaG, i * 2, (short)v);
            Marshal.WriteInt16(s_gammaB, i * 2, (short)v);
        }
        s_gammaRampPtr = Marshal.AllocHGlobal(32);
        Marshal.WriteIntPtr(s_gammaRampPtr, 0, s_gammaR);
        Marshal.WriteIntPtr(s_gammaRampPtr, 8, s_gammaG);
        Marshal.WriteIntPtr(s_gammaRampPtr, 16, s_gammaB);
        Marshal.WriteInt32(s_gammaRampPtr, 24, 256);

        ResetHints();

        s_quitFrames = EnvInt("FR_GLFW_QUIT_AFTER_FRAMES", -1);
        s_quitSeconds = EnvDouble("FR_GLFW_QUIT_AFTER_SECONDS", -1);
        s_dumpDir = Environment.GetEnvironmentVariable("FR_GLFW_DUMP_DIR");
        s_dumpEvery = EnvInt("FR_GLFW_DUMP_EVERY", 0);
        s_dumpFrames.Clear();
        string? df = Environment.GetEnvironmentVariable("FR_GLFW_DUMP_FRAMES");
        if (!string.IsNullOrEmpty(df))
            foreach (string part in df.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                if (int.TryParse(part, out int f)) s_dumpFrames.Add(f);

        s_inited = true;
        Console.WriteLine($"[FeatherRender.GLFW] glfwInit 完成：后端={s_backend}，缩放={s_scale.ToString(CultureInfo.InvariantCulture)}，GL 呈现由 FeatherRender 软件光栅器提供");
        return 1;
    }

    static void ResetHints()
    {
        s_hints.Clear();
        s_stringHints.Clear();
        s_hints[GlfwC.GLFW_RESIZABLE] = 1; s_hints[GlfwC.GLFW_VISIBLE] = 1; s_hints[GlfwC.GLFW_DECORATED] = 1;
        s_hints[GlfwC.GLFW_FOCUSED] = 1; s_hints[GlfwC.GLFW_AUTO_ICONIFY] = 1; s_hints[GlfwC.GLFW_FLOATING] = 0;
        s_hints[GlfwC.GLFW_MAXIMIZED] = 0; s_hints[GlfwC.GLFW_CENTER_CURSOR] = 1; s_hints[GlfwC.GLFW_TRANSPARENT_FRAMEBUFFER] = 0;
        s_hints[GlfwC.GLFW_FOCUS_ON_SHOW] = 1; s_hints[GlfwC.GLFW_SCALE_TO_MONITOR] = 0; s_hints[GlfwC.GLFW_MOUSE_PASSTHROUGH] = 0;
        s_hints[GlfwC.GLFW_CLIENT_API] = GlfwC.GLFW_OPENGL_API;
        s_hints[GlfwC.GLFW_CONTEXT_VERSION_MAJOR] = 1; s_hints[GlfwC.GLFW_CONTEXT_VERSION_MINOR] = 0;
        s_hints[GlfwC.GLFW_CONTEXT_REVISION] = 0;
        s_hints[GlfwC.GLFW_CONTEXT_ROBUSTNESS] = 0;
        s_hints[GlfwC.GLFW_OPENGL_FORWARD_COMPAT] = 0; s_hints[GLFW_OPENGL_DEBUG_CONTEXT] = 0;
        s_hints[GlfwC.GLFW_OPENGL_PROFILE] = 0;
        s_hints[GlfwC.GLFW_CONTEXT_RELEASE_BEHAVIOR] = 0; s_hints[GlfwC.GLFW_CONTEXT_NO_ERROR] = 0;
        s_hints[GlfwC.GLFW_CONTEXT_CREATION_API] = GlfwC.GLFW_NATIVE_CONTEXT_API;
    }

    public static void glfwTerminate()
    {
        foreach (var w in s_windows.ToArray()) DestroyWindow(w);
        if (s_backend == "sdl") GlfwSdl.Terminate();
        if (s_backend == "cocoa") GlfwCocoa.Terminate();
        s_inited = false;
        Console.WriteLine($"[FeatherRender.GLFW] glfwTerminate：共呈现 {s_frameCount} 帧，stub 调用 {StubCount} 次");
    }

    public static void glfwInitHint(int hint, int value) { /* 仅记录，不改变行为 */ }
    public static void glfwInitAllocator(nint allocator) { }
    public static void glfwInitVulkanLoader(nint loader) { }

    public static void glfwGetVersion(int* major, int* minor, int* rev)
    {
        if (major != null) *major = GlfwC.GLFW_VERSION_MAJOR;
        if (minor != null) *minor = GlfwC.GLFW_VERSION_MINOR;
        if (rev != null) *rev = GlfwC.GLFW_VERSION_REVISION;
    }

    public static byte* glfwGetVersionString() => (byte*)CString("3.4.0 FeatherRender GLFW");

    public static int glfwGetError(byte** description)
    {
        int err = s_lastError;
        if (description != null)
        {
            if (err != 0)
            {
                if (s_lastErrorDescPtr != 0) Marshal.FreeHGlobal(s_lastErrorDescPtr);
                s_lastErrorDescPtr = Marshal.StringToHGlobalAnsi(s_lastErrorDesc);
                *description = (byte*)s_lastErrorDescPtr;
            }
            else *description = null;
        }
        s_lastError = 0;
        return err;
    }

    public static nint glfwSetErrorCallback(nint callback)
    {
        s_errorCallbackOld = s_errorCallback;
        s_errorCallback = callback;
        return s_errorCallbackOld;
    }

    public static int glfwGetPlatform()
    {
        if (!s_inited) return Fail(GLFW_NOT_INITIALIZED, "GLFW 尚未初始化");
        return s_backend == "cocoa" ? GlfwC.GLFW_PLATFORM_COCOA : GlfwC.GLFW_PLATFORM_NULL;
    }

    public static int glfwPlatformSupported(int platform)
    {
        if (platform == GlfwC.GLFW_PLATFORM_NULL) return 1;
        if (platform == GlfwC.GLFW_PLATFORM_COCOA && OperatingSystem.IsMacOS()) return 1;
        return 0;
    }

    // ---------------------------------------------------------------- 显示器
    public static nint* glfwGetMonitors(int* count)
    {
        if (!s_inited) { Fail(GLFW_NOT_INITIALIZED, "GLFW 尚未初始化"); if (count != null) *count = 0; return null; }
        if (count != null) *count = 1;
        return (nint*)s_monitorArray;
    }

    public static nint glfwGetPrimaryMonitor() => s_inited ? MonitorHandle : 0;

    public static void glfwGetMonitorPos(nint monitor, int* xpos, int* ypos)
    {
        if (xpos != null) *xpos = 0;
        if (ypos != null) *ypos = 0;
    }

    public static void glfwGetMonitorWorkarea(nint monitor, int* xpos, int* ypos, int* width, int* height)
    {
        if (xpos != null) *xpos = 0;
        if (ypos != null) *ypos = 25;
        if (width != null) *width = 2560;
        if (height != null) *height = 1415;
    }

    public static void glfwGetMonitorPhysicalSize(nint monitor, int* widthMM, int* heightMM)
    {
        if (widthMM != null) *widthMM = 600;
        if (heightMM != null) *heightMM = 340;
    }

    public static void glfwGetMonitorContentScale(nint monitor, float* xscale, float* yscale)
    {
        if (xscale != null) *xscale = 1f;
        if (yscale != null) *yscale = 1f;
    }

    public static byte* glfwGetMonitorName(nint monitor) => (byte*)CString("FeatherRender Virtual Display");

    public static void glfwSetMonitorUserPointer(nint monitor, nint pointer) => s_monitorUserPointer = pointer;
    public static nint glfwGetMonitorUserPointer(nint monitor) => s_monitorUserPointer;

    public static nint glfwSetMonitorCallback(nint callback)
    {
        nint old = s_monitorCallback;
        s_monitorCallback = callback;
        return old;
    }

    public static nint glfwGetVideoModes(nint monitor, int* count)
    {
        if (count != null) *count = 1;
        return s_videoModePtr;
    }

    public static nint glfwGetVideoMode(nint monitor) => s_videoModePtr;
    public static void glfwSetGamma(nint monitor, float gamma) { }
    public static nint glfwGetGammaRamp(nint monitor) => s_gammaRampPtr;
    public static void glfwSetGammaRamp(nint monitor, nint ramp) { }

    // ---------------------------------------------------------------- 窗口 hints / 创建销毁
    public static void glfwDefaultWindowHints() => ResetHints();

    public static void glfwWindowHint(int hint, int value) => s_hints[hint] = value;

    public static void glfwWindowHintString(int hint, byte* value) => s_stringHints[hint] = Str(value);

    internal static WindowState? W(nint handle)
    {
        if (handle == 0) return null;
        try { return GCHandle.FromIntPtr(handle).Target as WindowState; } catch { return null; }
    }

    public static nint glfwCreateWindow(int width, int height, byte* title, nint monitor, nint share)
    {
        if (!s_inited) { Fail(GLFW_NOT_INITIALIZED, "GLFW 尚未初始化"); return 0; }
        if (width <= 0 || height <= 0) { Fail(GLFW_INVALID_VALUE, "窗口尺寸必须为正"); return 0; }

        var w = new WindowState
        {
            Width = width, Height = height,
            Title = Str(title),
            Resizable = s_hints.GetValueOrDefault(GlfwC.GLFW_RESIZABLE) != 0,
            Visible = s_hints.GetValueOrDefault(GlfwC.GLFW_VISIBLE) != 0,
            Decorated = s_hints.GetValueOrDefault(GlfwC.GLFW_DECORATED) != 0,
            Floating = s_hints.GetValueOrDefault(GlfwC.GLFW_FLOATING) != 0,
            Maximized = s_hints.GetValueOrDefault(GlfwC.GLFW_MAXIMIZED) != 0,
            AutoIconify = s_hints.GetValueOrDefault(GlfwC.GLFW_AUTO_ICONIFY) != 0,
            CenterCursor = s_hints.GetValueOrDefault(GlfwC.GLFW_CENTER_CURSOR) != 0,
            Transparent = s_hints.GetValueOrDefault(GlfwC.GLFW_TRANSPARENT_FRAMEBUFFER) != 0,
            FocusOnShow = s_hints.GetValueOrDefault(GlfwC.GLFW_FOCUS_ON_SHOW) != 0,
            MousePassthrough = s_hints.GetValueOrDefault(GlfwC.GLFW_MOUSE_PASSTHROUGH) != 0,
            ScaleToMonitor = s_hints.GetValueOrDefault(GlfwC.GLFW_SCALE_TO_MONITOR) != 0,
            Monitor = monitor,
            CursorMode = GlfwC.GLFW_CURSOR_NORMAL,
        };
        foreach (var kv in s_hints) w.Hints[kv.Key] = kv.Value;
        foreach (var kv in s_stringHints) w.StringHints[kv.Key] = kv.Value;

        w.FbWidth = Math.Max(1, (int)MathF.Round(width * s_scale));
        w.FbHeight = Math.Max(1, (int)MathF.Round(height * s_scale));
        w.Handle = GCHandle.ToIntPtr(w.SelfGc = GCHandle.Alloc(w));
        s_windows.Add(w);

        // 建立（或重建）FeatherRender 软件 GL 上下文：默认帧缓冲 = 窗口帧缓冲
        GL.Initialize(w.FbWidth, w.FbHeight);
        s_current = w;

        bool cocoaOk = false, sdlOk = false;
        if (s_backend == "cocoa") cocoaOk = GlfwCocoa.Create(w);
        if (s_backend == "sdl")
        {
            sdlOk = GlfwSdl.Create(w);
            if (!sdlOk) s_backend = "headless"; // 单窗口创建失败时降级
        }

        int ctxMajor = w.Hints.GetValueOrDefault(GlfwC.GLFW_CONTEXT_VERSION_MAJOR, 1);
        int ctxMinor = w.Hints.GetValueOrDefault(GlfwC.GLFW_CONTEXT_VERSION_MINOR, 0);
        string be = sdlOk ? "sdl" : cocoaOk ? "cocoa" : "headless";
        Console.WriteLine($"[FeatherRender.GLFW] 创建窗口 {width}x{height}（帧缓冲 {w.FbWidth}x{w.FbHeight}，后端 {be}，请求上下文 {ctxMajor}.{ctxMinor}，共享={share != 0}）");
        return w.Handle;
    }

    static void DestroyWindow(WindowState w)
    {
        GlfwSdl.Destroy(w.Handle);
        if (w.CocoaWindow != 0) GlfwCocoa.Destroy(w);
        if (!s_windows.Remove(w)) return;
        if (s_current == w) s_current = null;
        if (w.SelfGc.IsAllocated) w.SelfGc.Free();
        w.Handle = 0;
    }

    public static void glfwDestroyWindow(nint window)
    {
        var w = W(window);
        if (w != null) DestroyWindow(w);
    }

    public static int glfwWindowShouldClose(nint window)
    {
        var w = W(window);
        return w != null && w.ShouldClose ? 1 : 0;
    }

    public static void glfwSetWindowShouldClose(nint window, int value)
    {
        var w = W(window);
        if (w != null) w.ShouldClose = value != 0;
    }

    public static byte* glfwGetWindowTitle(nint window)
    {
        var w = W(window);
        return w == null ? null : (byte*)CString(w.Title);
    }

    public static void glfwSetWindowTitle(nint window, byte* title)
    {
        var w = W(window);
        if (w == null) return;
        w.Title = Str(title);
        if (w.CocoaWindow != 0) GlfwCocoa.SetTitle(w, w.Title);
    }

    public static void glfwSetWindowIcon(nint window, int count, nint images) { }

    public static void glfwGetWindowPos(nint window, int* xpos, int* ypos)
    {
        var w = W(window);
        if (xpos != null) *xpos = w?.WinX ?? 0;
        if (ypos != null) *ypos = w?.WinY ?? 0;
    }

    public static void glfwSetWindowPos(nint window, int xpos, int ypos)
    {
        var w = W(window);
        if (w == null) return;
        w.WinX = xpos; w.WinY = ypos;
    }

    public static void glfwGetWindowSize(nint window, int* width, int* height)
    {
        var w = W(window);
        if (width != null) *width = w?.Width ?? 0;
        if (height != null) *height = w?.Height ?? 0;
    }

    public static void glfwSetWindowSizeLimits(nint window, int minwidth, int minheight, int maxwidth, int maxheight) { }

    public static void glfwSetWindowAspectRatio(nint window, int numer, int denom) { }

    /// <summary>改变窗口 / 帧缓冲尺寸：重设默认帧缓冲并触发尺寸回调（GLFW 语义）。</summary>
    public static void glfwSetWindowSize(nint window, int width, int height)
    {
        var w = W(window);
        if (w == null || width <= 0 || height <= 0) return;
        if (w.Width == width && w.Height == height) return;
        w.Width = width; w.Height = height;
        int fbw = Math.Max(1, (int)MathF.Round(width * s_scale));
        int fbh = Math.Max(1, (int)MathF.Round(height * s_scale));
        w.FbWidth = fbw; w.FbHeight = fbh;
        GL.ResizeDefaultFramebuffer(fbw, fbh);
        if (s_backend == "sdl") GlfwSdl.SetSize(w, width, height);
        if (w.CocoaWindow != 0) GlfwCocoa.SetSize(w, width, height);
        InvokeSizeCallbacks(w);
    }

    internal static void InvokeSizeCallbacks(WindowState w)
    {
        nint h = w.Handle;
        if (w.CbWindowSize != 0) ((delegate* unmanaged[Cdecl]<nint, int, int, void>)w.CbWindowSize)(h, w.Width, w.Height);
        if (w.CbFramebufferSize != 0) ((delegate* unmanaged[Cdecl]<nint, int, int, void>)w.CbFramebufferSize)(h, w.FbWidth, w.FbHeight);
    }

    public static void glfwGetFramebufferSize(nint window, int* width, int* height)
    {
        var w = W(window);
        if (width != null) *width = w?.FbWidth ?? 0;
        if (height != null) *height = w?.FbHeight ?? 0;
    }

    public static void glfwGetWindowFrameSize(nint window, int* left, int* top, int* right, int* bottom)
    {
        if (left != null) *left = 0;
        if (top != null) *top = 0;
        if (right != null) *right = 0;
        if (bottom != null) *bottom = 0;
    }

    public static void glfwGetWindowContentScale(nint window, float* xscale, float* yscale)
    {
        if (xscale != null) *xscale = 1f;
        if (yscale != null) *yscale = 1f;
    }

    public static float glfwGetWindowOpacity(nint window) => 1f;
    public static void glfwSetWindowOpacity(nint window, float opacity) { }

    public static void glfwIconifyWindow(nint window)
    {
        var w = W(window);
        if (w == null) return;
        w.Iconified = true;
        if (w.CocoaWindow != 0) GlfwCocoa.Iconify(w);
    }

    public static void glfwRestoreWindow(nint window)
    {
        var w = W(window);
        if (w == null) return;
        bool was = w.Iconified || w.Maximized;
        w.Iconified = false; w.Maximized = false;
        if (w.CocoaWindow != 0) GlfwCocoa.Restore(w, was);
    }

    public static void glfwMaximizeWindow(nint window)
    {
        var w = W(window);
        if (w == null) return;
        w.Maximized = true;
        if (w.CocoaWindow != 0) GlfwCocoa.Maximize(w);
    }

    public static void glfwShowWindow(nint window)
    {
        var w = W(window);
        if (w == null) return;
        w.Visible = true;
        if (w.CocoaWindow != 0) GlfwCocoa.Show(w);
    }

    public static void glfwHideWindow(nint window)
    {
        var w = W(window);
        if (w == null) return;
        w.Visible = false;
        if (w.CocoaWindow != 0) GlfwCocoa.Hide(w);
    }

    public static void glfwFocusWindow(nint window)
    {
        var w = W(window);
        if (w != null) w.Focused = true;
    }

    public static void glfwRequestWindowAttention(nint window) { }
    public static nint glfwGetWindowMonitor(nint window) => W(window)?.Monitor ?? 0;

    public static void glfwSetWindowMonitor(nint window, nint monitor, int xpos, int ypos, int width, int height, int refreshRate)
    {
        var w = W(window);
        if (w == null) return;
        w.Monitor = monitor;
        if (width > 0 && height > 0 && (w.Width != width || w.Height != height))
            glfwSetWindowSize(window, width, height);
    }

    public static int glfwGetWindowAttrib(nint window, int attrib)
    {
        var w = W(window);
        if (w == null) return 0;
        switch (attrib)
        {
            case GlfwC.GLFW_FOCUSED: return w.Focused ? 1 : 0;
            case GlfwC.GLFW_ICONIFIED: return w.Iconified ? 1 : 0;
            case GlfwC.GLFW_VISIBLE: return w.Visible ? 1 : 0;
            case GlfwC.GLFW_RESIZABLE: return w.Resizable ? 1 : 0;
            case GlfwC.GLFW_DECORATED: return w.Decorated ? 1 : 0;
            case GlfwC.GLFW_FLOATING: return w.Floating ? 1 : 0;
            case GlfwC.GLFW_MAXIMIZED: return w.Maximized ? 1 : 0;
            case GlfwC.GLFW_AUTO_ICONIFY: return w.AutoIconify ? 1 : 0;
            case GlfwC.GLFW_CENTER_CURSOR: return w.CenterCursor ? 1 : 0;
            case GlfwC.GLFW_TRANSPARENT_FRAMEBUFFER: return w.Transparent ? 1 : 0;
            case GlfwC.GLFW_HOVERED: return w.Hovered ? 1 : 0;
            case GlfwC.GLFW_FOCUS_ON_SHOW: return w.FocusOnShow ? 1 : 0;
            case GlfwC.GLFW_MOUSE_PASSTHROUGH: return w.MousePassthrough ? 1 : 0;
            case GlfwC.GLFW_SCALE_TO_MONITOR: return w.ScaleToMonitor ? 1 : 0;
            default:
                if (w.Hints.TryGetValue(attrib, out int v)) return v;
                return Fail(GLFW_INVALID_ENUM, $"未知窗口属性 0x{attrib:X}");
        }
    }

    public static void glfwSetWindowAttrib(nint window, int attrib, int value)
    {
        var w = W(window);
        if (w == null) return;
        switch (attrib)
        {
            case GlfwC.GLFW_RESIZABLE: w.Resizable = value != 0; break;
            case GlfwC.GLFW_DECORATED: w.Decorated = value != 0; break;
            case GlfwC.GLFW_FLOATING: w.Floating = value != 0; break;
            case GlfwC.GLFW_AUTO_ICONIFY: w.AutoIconify = value != 0; break;
            case GlfwC.GLFW_FOCUS_ON_SHOW: w.FocusOnShow = value != 0; break;
            case GlfwC.GLFW_MOUSE_PASSTHROUGH: w.MousePassthrough = value != 0; break;
            case GlfwC.GLFW_VISIBLE: w.Visible = value != 0; break;
            default: break;
        }
    }

    public static void glfwSetWindowUserPointer(nint window, nint pointer)
    {
        var w = W(window);
        if (w != null) w.UserPointer = pointer;
    }

    public static nint glfwGetWindowUserPointer(nint window) => W(window)?.UserPointer ?? 0;

    // 回调注册：返回旧指针
    public static nint glfwSetWindowPosCallback(nint window, nint callback) { var w = W(window); return w == null ? 0 : Swap(callback, ref w.CbWindowPos); }
    public static nint glfwSetWindowSizeCallback(nint window, nint callback) { var w = W(window); return w == null ? 0 : Swap(callback, ref w.CbWindowSize); }
    public static nint glfwSetWindowCloseCallback(nint window, nint callback) { var w = W(window); return w == null ? 0 : Swap(callback, ref w.CbWindowClose); }
    public static nint glfwSetWindowRefreshCallback(nint window, nint callback) { var w = W(window); return w == null ? 0 : Swap(callback, ref w.CbWindowRefresh); }
    public static nint glfwSetWindowFocusCallback(nint window, nint callback) { var w = W(window); return w == null ? 0 : Swap(callback, ref w.CbWindowFocus); }
    public static nint glfwSetWindowIconifyCallback(nint window, nint callback) { var w = W(window); return w == null ? 0 : Swap(callback, ref w.CbWindowIconify); }
    public static nint glfwSetWindowMaximizeCallback(nint window, nint callback) { var w = W(window); return w == null ? 0 : Swap(callback, ref w.CbWindowMaximize); }
    public static nint glfwSetFramebufferSizeCallback(nint window, nint callback) { var w = W(window); return w == null ? 0 : Swap(callback, ref w.CbFramebufferSize); }
    public static nint glfwSetWindowContentScaleCallback(nint window, nint callback) { var w = W(window); return w == null ? 0 : Swap(callback, ref w.CbWindowContentScale); }
    public static nint glfwSetKeyCallback(nint window, nint callback) { var w = W(window); return w == null ? 0 : Swap(callback, ref w.CbKey); }
    public static nint glfwSetCharCallback(nint window, nint callback) { var w = W(window); return w == null ? 0 : Swap(callback, ref w.CbChar); }
    public static nint glfwSetCharModsCallback(nint window, nint callback) { var w = W(window); return w == null ? 0 : Swap(callback, ref w.CbCharMods); }
    public static nint glfwSetMouseButtonCallback(nint window, nint callback) { var w = W(window); return w == null ? 0 : Swap(callback, ref w.CbMouseButton); }
    public static nint glfwSetCursorPosCallback(nint window, nint callback) { var w = W(window); return w == null ? 0 : Swap(callback, ref w.CbCursorPos); }
    public static nint glfwSetCursorEnterCallback(nint window, nint callback) { var w = W(window); return w == null ? 0 : Swap(callback, ref w.CbCursorEnter); }
    public static nint glfwSetScrollCallback(nint window, nint callback) { var w = W(window); return w == null ? 0 : Swap(callback, ref w.CbScroll); }
    public static nint glfwSetDropCallback(nint window, nint callback) { var w = W(window); return w == null ? 0 : Swap(callback, ref w.CbDrop); }

    // ---------------------------------------------------------------- 事件泵
    public static void glfwPollEvents()
    {
        if (!s_inited) return;
        if (s_backend == "sdl") GlfwSdl.PumpEvents();
        if (s_backend == "cocoa") GlfwCocoa.PumpEvents();
        foreach (var w in s_windows.ToArray())
        {
            if (w.CocoaWindow != 0)
            {
                GlfwCocoa.Poll(w, out bool closed, out int nw, out int nh);
                if (closed && !w.CloseNotified)
                {
                    w.CloseNotified = true;
                    if (w.CbWindowClose != 0)
                        ((delegate* unmanaged[Cdecl]<nint, void>)w.CbWindowClose)(w.Handle);
                    else w.ShouldClose = true;
                }
                if (nw > 0 && nh > 0 && (nw != w.Width || nh != w.Height))
                {
                    w.Width = nw; w.Height = nh;
                    w.FbWidth = Math.Max(1, (int)MathF.Round(nw * s_scale));
                    w.FbHeight = Math.Max(1, (int)MathF.Round(nh * s_scale));
                    GL.ResizeDefaultFramebuffer(w.FbWidth, w.FbHeight);
                    InvokeSizeCallbacks(w);
                }
            }
        }
        CheckTimedQuit();
    }

    public static void glfwWaitEvents()
    {
        glfwPollEvents();
        Thread.Sleep(16);
    }

    public static void glfwWaitEventsTimeout(double timeout)
    {
        glfwPollEvents();
        Thread.Sleep((int)Math.Clamp(timeout * 1000, 1, 100));
    }

    public static void glfwPostEmptyEvent() { }

    // ---------------------------------------------------------------- 输入模式 / 键鼠
    public static int glfwGetInputMode(nint window, int mode)
    {
        var w = W(window);
        if (w == null) return 0;
        return mode switch
        {
            GlfwC.GLFW_CURSOR => w.CursorMode,
            GlfwC.GLFW_STICKY_KEYS => w.StickyKeys,
            GlfwC.GLFW_STICKY_MOUSE_BUTTONS => w.StickyMouseButtons,
            GlfwC.GLFW_LOCK_KEY_MODS => w.LockKeyMods,
            GlfwC.GLFW_RAW_MOUSE_MOTION => w.RawMouseMotion,
            _ => 0,
        };
    }

    public static void glfwSetInputMode(nint window, int mode, int value)
    {
        var w = W(window);
        if (w == null) return;
        switch (mode)
        {
            case GlfwC.GLFW_CURSOR: w.CursorMode = value; break;
            case GlfwC.GLFW_STICKY_KEYS: w.StickyKeys = value; break;
            case GlfwC.GLFW_STICKY_MOUSE_BUTTONS: w.StickyMouseButtons = value; break;
            case GlfwC.GLFW_LOCK_KEY_MODS: w.LockKeyMods = value; break;
            case GlfwC.GLFW_RAW_MOUSE_MOTION: w.RawMouseMotion = value; break;
            default: Fail(GLFW_INVALID_ENUM, $"未知输入模式 0x{mode:X}"); break;
        }
    }

    public static int glfwRawMouseMotionSupported() => 0;

    public static byte* glfwGetKeyName(int key, int scancode)
    {
        string? name = key switch
        {
            32 => "Space", 39 => "Apostrophe", 44 => "Comma", 45 => "Minus", 46 => "Period", 47 => "Slash",
            256 => "Escape", 257 => "Enter", 258 => "Tab", 259 => "Backspace", 261 => "Delete", 268 => "Home", 269 => "End",
            280 => "CapsLock", 340 => "Left Shift", 344 => "Right Shift", 341 => "Left Control", 345 => "Right Control",
            342 => "Left Alt", 346 => "Right Alt", 263 => "Left", 262 => "Right", 265 => "Up", 264 => "Down",
            >= 48 and <= 57 => ((char)key).ToString(),
            >= 65 and <= 90 => ((char)key).ToString(),
            _ => null,
        };
        return name == null ? null : (byte*)CString(name);
    }

    public static int glfwGetKeyScancode(int key) => key;

    public static int glfwGetKey(nint window, int key)
    {
        var w = W(window);
        if (w == null || key < 0 || key >= w.Keys.Length) return 0;
        return w.Keys[key];
    }

    public static int glfwGetMouseButton(nint window, int button)
    {
        var w = W(window);
        if (w == null || button < 0 || button >= w.MouseButtons.Length) return 0;
        return w.MouseButtons[button];
    }

    public static void glfwGetCursorPos(nint window, double* xpos, double* ypos)
    {
        var w = W(window);
        if (xpos != null) *xpos = w?.CursorX ?? 0;
        if (ypos != null) *ypos = w?.CursorY ?? 0;
    }

    public static void glfwSetCursorPos(nint window, double xpos, double ypos)
    {
        var w = W(window);
        if (w == null) return;
        w.CursorX = xpos; w.CursorY = ypos;
        if (w.CocoaWindow != 0) GlfwCocoa.WarpCursor(w, xpos, ypos);
    }

    public static nint glfwCreateCursor(nint image, int xhot, int yhot) => CursorBase + 100;
    public static nint glfwCreateStandardCursor(int shape) => CursorBase + (shape & 0xFF) + 1;
    public static void glfwDestroyCursor(nint cursor) { }
    public static void glfwSetCursor(nint window, nint cursor) { var w = W(window); if (w != null) w.Cursor = cursor; }

    // ---------------------------------------------------------------- 手柄（占位：无设备）
    public static int glfwJoystickPresent(int jid) => 0;
    public static float* glfwGetJoystickAxes(int jid, int* count) { if (count != null) *count = 0; return null; }
    public static byte* glfwGetJoystickButtons(int jid, int* count) { if (count != null) *count = 0; return null; }
    public static byte* glfwGetJoystickHats(int jid, int* count) { if (count != null) *count = 0; return null; }
    public static byte* glfwGetJoystickName(int jid) => null;
    public static byte* glfwGetJoystickGUID(int jid) => null;
    public static void glfwSetJoystickUserPointer(int jid, nint pointer) => s_joystickUserPointers[jid] = pointer;
    public static nint glfwGetJoystickUserPointer(int jid) => s_joystickUserPointers.GetValueOrDefault(jid);
    public static int glfwJoystickIsGamepad(int jid) => 0;
    public static nint glfwSetJoystickCallback(nint callback) => 0;
    public static int glfwUpdateGamepadMappings(byte* mappings) => 0;
    public static byte* glfwGetGamepadName(int jid) => null;
    public static int glfwGetGamepadState(int jid, nint state) => 0;

    // ---------------------------------------------------------------- 剪贴板
    public static void glfwSetClipboardString(nint window, byte* str)
    {
        s_clipboard = Str(str);
        if (s_clipboardPtr != 0) { Marshal.FreeHGlobal(s_clipboardPtr); s_clipboardPtr = 0; }
    }

    public static byte* glfwGetClipboardString(nint window)
    {
        if (s_clipboardPtr == 0) s_clipboardPtr = Marshal.StringToHGlobalAnsi(s_clipboard);
        return (byte*)s_clipboardPtr;
    }

    // ---------------------------------------------------------------- 时间
    public static double glfwGetTime() => (s_inited ? s_clock.Elapsed.TotalSeconds : 0) + s_timeOffset;
    public static void glfwSetTime(double time) => s_timeOffset = time - (s_inited ? s_clock.Elapsed.TotalSeconds : 0);
    public static ulong glfwGetTimerValue() => (ulong)Stopwatch.GetTimestamp();
    public static ulong glfwGetTimerFrequency() => (ulong)Stopwatch.Frequency;

    // ---------------------------------------------------------------- 上下文 / 交换缓冲
    public static void glfwMakeContextCurrent(nint window)
    {
        s_current = W(window);
        if (s_current == null && window != 0) Fail(GLFW_INVALID_VALUE, "无效的窗口句柄");
    }

    public static nint glfwGetCurrentContext() => s_current?.Handle ?? 0;

    public static void glfwSwapBuffers(nint window)
    {
        var w = W(window);
        if (w == null) return;
        s_frameCount++;
        GL.HostFrameSerial = s_frameCount;

        var (gw, gh) = GL.DefaultFramebufferSize;
        int need = gw * gh * 4;
        if (s_frameScratch == null || s_frameScratch.Length < need) s_frameScratch = new byte[need];
        GL.ReadDefaultFramebufferTopDown(s_frameScratch.AsSpan(0, need));
        w.FbWidth = gw; w.FbHeight = gh;

        // 保留最近一帧（给 fr_glfw_read_frame / 测试 / 截帧）
        if (s_lastFrame == null || s_lastFrame.Length != need) s_lastFrame = new byte[need];
        Buffer.BlockCopy(s_frameScratch, 0, s_lastFrame, 0, need);
        s_lastFrameW = gw; s_lastFrameH = gh;

        if (s_backend == "sdl") GlfwSdl.Present(w.Handle, s_frameScratch, gw, gh);
        if (w.CocoaWindow != 0) GlfwCocoa.Present(w, s_frameScratch, gw, gh);
        MaybeDumpFrame(s_frameScratch, gw, gh);

        if (s_frameCount == 1 || s_frameCount % 120 == 0)
            Console.WriteLine($"[FeatherRender.GLFW] 第 {s_frameCount} 帧已呈现（{gw}x{gh}，窗口 {w.Width}x{w.Height}，{s_backend}）");

        CheckTimedQuit();
    }

    public static void glfwSwapInterval(int interval) => s_swapInterval = interval;

    public static int glfwExtensionSupported(byte* extension)
    {
        string ext = Str(extension);
        // GLFW 自报的扩展很少；GL 扩展由 glGetStringi 提供
        return ext is "GL_KHR_debug" or "GL_ARB_debug_output" ? 0 : 0;
    }

    // ---------------------------------------------------------------- 加载同目录 libGL + glfwGetProcAddress
    static nint GlLib()
    {
        if (s_glLibTried) return s_glLib;
        s_glLibTried = true;

        // 默认：本库自身（libglfw 同时导出 GL 入口 —— 窗口/呈现/GL 状态必须共享同一份核心实例）。
        string? env = Environment.GetEnvironmentVariable("FR_GLFW_GL_LIB");
        string self = SelfPath();
        if (!string.IsNullOrEmpty(env))
        {
            if (NativeLibrary.TryLoad(env, out s_glLib))
                Console.Error.WriteLine($"[FeatherRender.GLFW] 使用外部 GL 库（FR_GLFW_GL_LIB）：{env}");
        }
        else if (self.Length > 0)
        {
            // dlopen 同一路径会拿到同一个镜像句柄，dlsym 即可解析本库导出的 gl*
            if (NativeLibrary.TryLoad(self, out s_glLib)) { }
        }
        if (s_glLib == 0)
        {
            foreach (string c in new[] { "libGL.dylib", "libGL.so" })
                if (NativeLibrary.TryLoad(c, out s_glLib)) break;
        }
        Console.Error.WriteLine(s_glLib != 0
            ? $"[FeatherRender.GLFW] GL 入口来源：{(string.IsNullOrEmpty(env) ? "内置（libglfw 自身导出 " + self + "）" : env)}"
            : "[FeatherRender.GLFW] 警告：找不到 GL 入口，glfwGetProcAddress 将全部返回 null");
        return s_glLib;
    }

    public static nint glfwGetProcAddress(byte* procname)
    {
        if (procname == null) { Fail(GLFW_INVALID_VALUE, "procname 为空"); return 0; }
        string name = Str(procname);
        if (name.Length == 0) return 0;
        lock (s_glCache)
        {
            if (s_glCache.TryGetValue(name, out nint cached)) return cached;
            nint lib = GlLib();
            nint addr = 0;
            if (lib != 0) NativeLibrary.TryGetExport(lib, name, out addr);
            s_glCache[name] = addr;
            return addr;
        }
    }

    // ---------------------------------------------------------------- Vulkan（不支持，按 GLFW 语义返回空 / 0）
    public static int glfwVulkanSupported() => 0;
    public static byte** glfwGetRequiredInstanceExtensions(uint* count) { if (count != null) *count = 0; return null; }
    public static nint glfwGetInstanceProcAddress(nint instance, byte* procname) => 0;
    public static int glfwGetPhysicalDevicePresentationSupport(nint instance, nint device, uint queuefamily) => 0;
    public static int glfwCreateWindowSurface(nint instance, nint window, nint allocator, nint* surface) => 0;

    // ---------------------------------------------------------------- macOS 原生访问器
    public static nint glfwGetCocoaMonitor(nint monitor) => 0;
    public static nint glfwGetCocoaWindow(nint window) => W(window)?.CocoaWindow ?? 0;
    public static nint glfwGetNSGLContext(nint window) => 0;

    // ---------------------------------------------------------------- 自动退出 / 截帧（测试与自动化用）
    static void CheckTimedQuit()
    {
        bool quit = false;
        if (s_quitFrames > 0 && s_frameCount >= s_quitFrames) quit = true;
        if (s_quitSeconds > 0 && glfwGetTime() >= s_quitSeconds) quit = true;
        if (!quit) return;
        if (s_quitAt < 0)
        {
            s_quitAt = glfwGetTime();
            if (!s_autoQuitReported)
            {
                s_autoQuitReported = true;
                Console.WriteLine($"[FeatherRender.GLFW] 达到自动退出条件（帧 {s_frameCount}，时间 {glfwGetTime():F1}s），请求关闭窗口");
            }
        }
        foreach (var w in s_windows) w.ShouldClose = true;

        // 宿主若不响应 windowShouldClose（或还没走到退出逻辑），宽限几秒后直接结束进程
        double grace = EnvDouble("FR_GLFW_QUIT_GRACE", 8);
        if (glfwGetTime() - s_quitAt > grace)
        {
            Console.WriteLine($"[FeatherRender.GLFW] 宽限 {grace:F0}s 已到，直接结束进程（帧 {s_frameCount}）");
            Console.Out.Flush(); Console.Error.Flush();
            Environment.Exit(0);
        }
    }

    static void MaybeDumpFrame(byte[] rgba, int width, int height)
    {
        if (string.IsNullOrEmpty(s_dumpDir)) return;
        bool want = s_dumpFrames.Contains(s_frameCount) || (s_dumpEvery > 0 && s_frameCount % s_dumpEvery == 0);
        if (!want || !s_dumped.Add(s_frameCount)) return;
        try
        {
            Directory.CreateDirectory(s_dumpDir!);
            string path = Path.Combine(s_dumpDir!, $"frame_{s_frameCount:D5}.ppm");
            using var fs = new FileStream(path, FileMode.Create, FileAccess.Write);
            byte[] header = Encoding.ASCII.GetBytes($"P6\n{width} {height}\n255\n");
            fs.Write(header, 0, header.Length);
            byte[] row = new byte[width * 3];
            for (int y = 0; y < height; y++)
            {
                int src = y * width * 4;
                for (int x = 0; x < width; x++)
                {
                    row[x * 3] = rgba[src + x * 4];
                    row[x * 3 + 1] = rgba[src + x * 4 + 1];
                    row[x * 3 + 2] = rgba[src + x * 4 + 2];
                }
                fs.Write(row, 0, row.Length);
            }
            Console.WriteLine($"[FeatherRender.GLFW] 截帧 → {path}");
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"[FeatherRender.GLFW] 截帧失败：{e.Message}");
        }
    }

    // ---------------------------------------------------------------- 给扩展入口 / 测试用
    internal static byte[]? LastFrame => s_lastFrame;
    internal static int LastFrameW => s_lastFrameW;
    internal static int LastFrameH => s_lastFrameH;
    internal static string Backend => s_backend;
    internal static int FrameCount => s_frameCount;
    internal static WindowState? CurrentWindow => s_current;
    internal static float Scale => s_scale;
    internal static IReadOnlyList<WindowState> Windows => s_windows;

    internal static void InjectKey(WindowState w, int key, int scancode, int action, int mods)
    {
        if (key >= 0 && key < w.Keys.Length)
            w.Keys[key] = action == GlfwC.GLFW_RELEASE ? (byte)0 : (byte)action;
        if (w.CbKey != 0)
            ((delegate* unmanaged[Cdecl]<nint, int, int, int, int, void>)w.CbKey)(w.Handle, key, scancode, action, mods);
        if (action != GlfwC.GLFW_RELEASE && w.CbChar != 0 && key >= 32 && key < 127)
            ((delegate* unmanaged[Cdecl]<nint, uint, void>)w.CbChar)(w.Handle, (uint)key);
    }

    internal static void InjectMouseButton(WindowState w, int button, int action, int mods)
    {
        if (button >= 0 && button < w.MouseButtons.Length)
            w.MouseButtons[button] = action == GlfwC.GLFW_RELEASE ? (byte)0 : (byte)action;
        if (w.CbMouseButton != 0)
            ((delegate* unmanaged[Cdecl]<nint, int, int, int, void>)w.CbMouseButton)(w.Handle, button, action, mods);
    }

    internal static void InjectCursorPos(WindowState w, double x, double y, bool invoke)
    {
        w.CursorX = x; w.CursorY = y;
        if (invoke && w.CbCursorPos != 0)
            ((delegate* unmanaged[Cdecl]<nint, double, double, void>)w.CbCursorPos)(w.Handle, x, y);
    }

    internal static void InjectScroll(WindowState w, double dx, double dy)
    {
        w.ScrollX = dx; w.ScrollY = dy;
        if (w.CbScroll != 0)
            ((delegate* unmanaged[Cdecl]<nint, double, double, void>)w.CbScroll)(w.Handle, dx, dy);
    }
}
