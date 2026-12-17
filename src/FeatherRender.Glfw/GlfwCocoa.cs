// SPDX-License-Identifier: MIT
using System.Runtime.InteropServices;
using System.Text;

namespace FeatherRender.Glfw;

/// <summary>
/// macOS Cocoa 呈现后端：不依赖 GLFW / OpenGL，直接用 objc_msgSend 操作 NSWindow + CALayer，
/// 把 FeatherRender 软件帧缓冲（RGBA8，自上而下）包成 CGImage 设为 layer.contents。
/// 只在 macOS arm64 上启用，其余情况退回 headless（内存帧）。
/// </summary>
internal static unsafe class GlfwCocoa
{
    const string Objc = "/usr/lib/libobjc.A.dylib";
    const string CG = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    const string CF = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    [StructLayout(LayoutKind.Sequential)]
    struct CGRect { public double X, Y, W, H; }

    [StructLayout(LayoutKind.Sequential)]
    struct CGPoint { public double X, Y; }

    [DllImport(Objc)] static extern nint objc_getClass(byte* name);
    [DllImport(Objc)] static extern nint sel_registerName(byte* name);

    [DllImport(Objc, EntryPoint = "objc_msgSend")] static extern nint Send(nint obj, nint sel);
    [DllImport(Objc, EntryPoint = "objc_msgSend")] static extern nint SendP(nint obj, nint sel, nint arg);
    [DllImport(Objc, EntryPoint = "objc_msgSend")] static extern nint SendI(nint obj, nint sel, int arg);
    [DllImport(Objc, EntryPoint = "objc_msgSend")] static extern nint SendSize(nint obj, nint sel, double w, double h);
    [DllImport(Objc, EntryPoint = "objc_msgSend")] static extern nint SendRect(nint obj, nint sel, CGRect rect, nuint style, nuint backing, int deferFlag);
    [DllImport(Objc, EntryPoint = "objc_msgSend")] static extern CGRect SendRectRet(nint obj, nint sel);
    [DllImport(Objc, EntryPoint = "objc_msgSend")] static extern nint SendEvent(nint obj, nint sel, nuint mask, nint until, nint mode, int dequeue);
    [DllImport(Objc, EntryPoint = "objc_msgSend")] static extern void SendV(nint obj, nint sel);
    [DllImport(Objc, EntryPoint = "objc_msgSend")] static extern void SendVP(nint obj, nint sel, nint arg);
    [DllImport(Objc, EntryPoint = "objc_msgSend")] static extern void SendVI(nint obj, nint sel, int arg);

    [DllImport(CF)] static extern nint CFStringCreateWithCString(nint alloc, byte* cstr, uint encoding);
    [DllImport(CF)] static extern void CFRelease(nint cf);
    const uint kCFStringEncodingUTF8 = 0x08000100;

    [DllImport(CG)] static extern nint CGColorSpaceCreateDeviceRGB();
    [DllImport(CG)] static extern nint CGDataProviderCreateWithData(nint info, nint data, nuint size, nint releaseData);
    [DllImport(CG)] static extern nint CGImageCreate(nuint width, nuint height, nuint bitsPerComponent, nuint bitsPerPixel,
        nuint bytesPerRow, nint space, uint bitmapInfo, nint provider, nint decode, int shouldInterpolate, int intent);
    [DllImport(CG)] static extern void CGImageRelease(nint image);
    [DllImport(CG)] static extern void CGDataProviderRelease(nint provider);
    [DllImport(CG)] static extern void CGWarpMouseCursorPosition(CGPoint p);

    static nint s_app;
    static nint s_colorSpace;
    static bool s_inited;
    static readonly Dictionary<string, nint> s_sels = new();
    static readonly Dictionary<string, nint> s_strings = new();

    static nint Sel(string name)
    {
        if (!s_sels.TryGetValue(name, out nint s))
        {
            byte[] b = Encoding.UTF8.GetBytes(name + "\0");
            fixed (byte* p = b) s = sel_registerName(p);
            s_sels[name] = s;
        }
        return s;
    }

    static nint Cls(string name)
    {
        byte[] b = Encoding.UTF8.GetBytes(name + "\0");
        fixed (byte* p = b) return objc_getClass(p);
    }

    static nint NSString(string value)
    {
        if (s_strings.TryGetValue(value, out nint p)) return p;
        byte[] bytes = Encoding.UTF8.GetBytes(value + "\0");
        fixed (byte* b = bytes) p = CFStringCreateWithCString(0, b, kCFStringEncodingUTF8);
        s_strings[value] = p;
        return p;
    }

    public static bool TryInit()
    {
        if (s_inited) return true;
        if (!OperatingSystem.IsMacOS() || RuntimeInformation.ProcessArchitecture != Architecture.Arm64)
        {
            Console.Error.WriteLine($"[FeatherRender.GLFW] Cocoa 跳过：os={OperatingSystem.IsMacOS()} arch={RuntimeInformation.ProcessArchitecture}");
            return false;
        }
        try
        {
            // .NET 进程默认没链接 AppKit/QuartzCore，NSApplication 等类还没注册 —— 先 dlopen 把框架拉进来
            NativeLibrary.TryLoad("/System/Library/Frameworks/AppKit.framework/AppKit", out _);
            NativeLibrary.TryLoad("/System/Library/Frameworks/QuartzCore.framework/QuartzCore", out _);
            nint app = Send(Cls("NSApplication"), Sel("sharedApplication"));
            if (app == 0)
            {
                Console.Error.WriteLine("[FeatherRender.GLFW] Cocoa 跳过：sharedApplication 为空（无 WindowServer 会话？）");
                return false;
            }
            SendI(app, Sel("setActivationPolicy:"), 0); // NSApplicationActivationPolicyRegular
            SendV(app, Sel("finishLaunching"));
            s_app = app;
            s_colorSpace = CGColorSpaceCreateDeviceRGB();
            s_inited = true;
            return true;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"[FeatherRender.GLFW] Cocoa 初始化失败，退回 headless：{e.Message}");
            return false;
        }
    }

    public static bool Create(WindowState w)
    {
        if (!s_inited) return false;
        try
        {
            nint alloc = Send(Cls("NSWindow"), Sel("alloc"));
            var rect = new CGRect { X = 80, Y = 80, W = w.Width, H = w.Height };
            nuint style = (w.Decorated ? 1u : 0u) | 2u /* closable */ | 4u /* miniaturizable */ | (w.Resizable ? 8u : 0u);
            nint win = SendRect(alloc, Sel("initWithContentRect:styleMask:backing:defer:"), rect, style, 2 /* buffered */, 0);
            if (win == 0) return false;
            SendVI(win, Sel("setReleasedWhenClosed:"), 0);
            SendI(win, Sel("setHasShadow:"), 1);
            SendP(win, Sel("setTitle:"), NSString(w.Title));

            nint view = Send(win, Sel("contentView"));
            SendVI(view, Sel("setWantsLayer:"), 1);
            nint layer = Send(view, Sel("layer"));
            if (layer == 0) return false;
            SendVI(layer, Sel("setOpaque:"), 1);
            SendP(layer, Sel("setContentsGravity:"), NSString("resize"));
            SendVI(layer, Sel("setNeedsDisplayOnBoundsChange:"), 1);

            w.CocoaWindow = win;
            w.CocoaView = view;
            w.CocoaLayer = layer;
            if (w.Visible) Show(w);
            return true;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"[FeatherRender.GLFW] Cocoa 创建窗口失败：{e.Message}");
            return false;
        }
    }

    public static void Destroy(WindowState w)
    {
        try
        {
            if (w.CocoaWindow != 0)
            {
                SendP(w.CocoaWindow, Sel("orderOut:"), 0);
                SendV(w.CocoaWindow, Sel("close"));
            }
        }
        catch { }
        if (w.CocoaPixels != 0) { Marshal.FreeHGlobal(w.CocoaPixels); w.CocoaPixels = 0; }
        w.CocoaWindow = w.CocoaView = w.CocoaLayer = 0;
        w.CocoaShown = false;
    }

    public static void Present(WindowState w, byte[] rgba, int width, int height)
    {
        if (w.CocoaLayer == 0 || s_colorSpace == 0) return;
        try
        {
            if (w.CocoaW != width || w.CocoaH != height || w.CocoaPixels == 0)
            {
                if (w.CocoaPixels != 0) Marshal.FreeHGlobal(w.CocoaPixels);
                w.CocoaPixels = Marshal.AllocHGlobal(width * height * 4);
                w.CocoaW = width; w.CocoaH = height;
            }
            Marshal.Copy(rgba, 0, w.CocoaPixels, width * height * 4);
            nint provider = CGDataProviderCreateWithData(0, w.CocoaPixels, (nuint)(width * height * 4), 0);
            if (provider == 0) return;
            // kCGImageAlphaNoneSkipLast = 5：忽略 alpha，直接按 RGBA 显示
            nint image = CGImageCreate((nuint)width, (nuint)height, 8, 32, (nuint)(width * 4), s_colorSpace, 5,
                provider, 0, 0, 0);
            CGDataProviderRelease(provider);
            if (image == 0) return;
            SendVP(w.CocoaLayer, Sel("setContents:"), image);
            CGImageRelease(image);
            SendV(Cls("CATransaction"), Sel("flush"));
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"[FeatherRender.GLFW] Cocoa 呈现失败：{e.Message}");
        }
    }

    public static void PumpEvents()
    {
        if (!s_inited || s_app == 0) return;
        try
        {
            nint until = Send(Cls("NSDate"), Sel("distantPast"));
            nint mode = NSString("kCFRunLoopDefaultMode");
            for (int i = 0; i < 128; i++)
            {
                nint ev = SendEvent(s_app, Sel("nextEventMatchingMask:untilDate:inMode:dequeue:"), nuint.MaxValue, until, mode, 1);
                if (ev == 0) break;
                SendVP(s_app, Sel("sendEvent:"), ev);
            }
            SendV(s_app, Sel("updateWindows"));
        }
        catch { }
    }

    public static void Poll(WindowState w, out bool closed, out int width, out int height)
    {
        closed = false; width = 0; height = 0;
        if (w.CocoaWindow == 0) return;
        try
        {
            int vis = (int)Send(w.CocoaWindow, Sel("isVisible"));
            if (w.Visible && w.CocoaShown && vis == 0) closed = true;
            if (w.CocoaView != 0)
            {
                CGRect b = SendRectRet(w.CocoaView, Sel("bounds"));
                if (b.W >= 1 && b.H >= 1) { width = (int)Math.Round(b.W); height = (int)Math.Round(b.H); }
            }
        }
        catch { }
    }

    public static void SetTitle(WindowState w, string title)
    {
        if (w.CocoaWindow != 0) SendP(w.CocoaWindow, Sel("setTitle:"), NSString(title));
    }

    public static void Show(WindowState w)
    {
        if (w.CocoaWindow == 0) return;
        SendVP(w.CocoaWindow, Sel("makeKeyAndOrderFront:"), 0);
        SendVI(s_app, Sel("activateIgnoringOtherApps:"), 1);
        w.CocoaShown = true;
    }

    public static void Hide(WindowState w)
    {
        if (w.CocoaWindow != 0) SendP(w.CocoaWindow, Sel("orderOut:"), 0);
    }

    public static void SetSize(WindowState w, int width, int height)
    {
        if (w.CocoaWindow == 0) return;
        SendSize(w.CocoaWindow, Sel("setContentSize:"), width, height);
    }

    public static void WarpCursor(WindowState w, double x, double y)
    {
        // 简单实现：把鼠标移到窗口左上角起算的客户端坐标（受 Retina 缩放影响，仅尽力而为）
        SendVI(w.CocoaWindow, Sel("setAcceptsMouseMovedEvents:"), 1);
        CGWarpMouseCursorPosition(new CGPoint { X = 80 + x, Y = 900 - y });
    }

    public static void Iconify(WindowState w)
    {
        if (w.CocoaWindow != 0) SendP(w.CocoaWindow, Sel("performMiniaturize:"), 0);
    }

    public static void Restore(WindowState w, bool wasMinimizedOrZoomed)
    {
        if (w.CocoaWindow != 0 && wasMinimizedOrZoomed) SendP(w.CocoaWindow, Sel("deminiaturize:"), 0);
    }

    public static void Maximize(WindowState w)
    {
        if (w.CocoaWindow != 0) SendP(w.CocoaWindow, Sel("zoom:"), 0);
    }

    public static void Terminate()
    {
        s_inited = false;
    }
}
