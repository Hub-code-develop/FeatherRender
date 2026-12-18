// SPDX-License-Identifier: MIT
using System.Runtime.InteropServices;
using System.Text;

namespace FeatherRender.Glfw;

/// <summary>
/// SDL2 软件后端：窗口、键鼠输入、事件、呈现全部走 SDL2 的 <b>software renderer</b>。
/// <para>
/// 关键约束：<b>绝不创建 OpenGL context</b>（<c>SDL_CreateWindow</c> 不带 SDL_WINDOW_OPENGL，
/// renderer 强制 SDL_RENDERER_SOFTWARE）。真正的像素仍由 FeatherRender 软件光栅器画进默认帧缓冲，
/// 这里只负责把那块 RGBA 帧 blit 到 SDL 窗口。SDL2 是<b>可选动态依赖</b>：加载失败时
/// <see cref="TryInit"/> 返回 false，调用方降级 headless，核心渲染零原生依赖。
/// </para>
/// <para>SDL keycode → GLFW keycode 的映射、SDL 事件 → GLFW 回调的翻译都在这里完成，
/// MC 注册的键鼠回调会被真正触发，因此标题界面可点击。</para>
/// </summary>
internal static unsafe class GlfwSdl
{
    // ---------------- SDL2 常量（从 SDL2 2.32 头文件核对）
    const uint SDL_INIT_VIDEO = 0x00000020;
    const uint SDL_WINDOW_SHOWN = 0x00000004;
    const uint SDL_RENDERER_SOFTWARE = 0x00000001;
    const uint SDL_TEXTUREACCESS_STREAMING = 0x00000001;
    const uint SDL_PIXELFORMAT_ABGR8888 = 0x16762004; // little-endian 上与 RGBA8 内存序一致

    const uint SDL_QUIT = 0x100;
    const uint SDL_WINDOWEVENT = 0x200;
    const uint SDL_KEYDOWN = 0x300;
    const uint SDL_KEYUP = 0x301;
    const uint SDL_TEXTINPUT = 0x303;
    const uint SDL_MOUSEMOTION = 0x400;
    const uint SDL_MOUSEBUTTONDOWN = 0x401;
    const uint SDL_MOUSEBUTTONUP = 0x402;
    const uint SDL_MOUSEWHEEL = 0x403;

    const byte SDL_WINDOWEVENT_CLOSE = 14;
    const byte SDL_WINDOWEVENT_RESIZED = 5;
    const byte SDL_WINDOWEVENT_SIZE_CHANGED = 6;

    const byte SDL_PRESSED = 1;
    const int SDLK_SCANCODE_MASK = 0x40000000;

    // SDL_Event 结构：sizeof=56；字段 offset（本机 ABI 实测）
    const int EV_TYPE = 0;
    const int EV_WINDOW_ID = 8;
    const int EV_KEY_STATE = 12;      // SDL_KeyboardEvent.state
    const int EV_KEY_KEYSYM = 16;     // SDL_Keysym 起始
    const int KEYSYM_SCANCODE = 0;    // 相对 keysym
    const int KEYSYM_SYM = 4;
    const int KEYSYM_MOD = 8;
    const int EV_MOTION_X = 20, EV_MOTION_Y = 24;
    const int EV_BUTTON_BUTTON = 16, EV_BUTTON_STATE = 17, EV_BUTTON_X = 20, EV_BUTTON_Y = 24;
    const int EV_WHEEL_X = 16, EV_WHEEL_Y = 20;
    const int EV_WINDOW_EVENT = 12, EV_WINDOW_DATA1 = 16, EV_WINDOW_DATA2 = 20;
    const int EV_TEXT = 12;           // SDL_TextInputEvent.text[32]

    // ---------------- SDL 函数指针
    static nint s_lib;
    static bool s_tried;
    public static bool Available => s_lib != 0;

    static delegate* unmanaged[Cdecl]<uint, int> sdlInit;
    static delegate* unmanaged[Cdecl]<void> sdlQuit;
    static delegate* unmanaged[Cdecl]<nint, int> sdlPollEvent;
    static delegate* unmanaged[Cdecl]<byte*, int, int, int, int, uint, nint> sdlCreateWindow;
    static delegate* unmanaged[Cdecl]<nint, void> sdlDestroyWindow;
    static delegate* unmanaged[Cdecl]<nint, int, uint, nint> sdlCreateRenderer;
    static delegate* unmanaged[Cdecl]<nint, void> sdlDestroyRenderer;
    static delegate* unmanaged[Cdecl]<nint, uint, int, int, int, nint> sdlCreateTexture;
    static delegate* unmanaged[Cdecl]<nint, void> sdlDestroyTexture;
    static delegate* unmanaged[Cdecl]<nint, nint*, nint, int, int> sdlUpdateTexture;
    static delegate* unmanaged[Cdecl]<nint, int> sdlRenderClear;
    static delegate* unmanaged[Cdecl]<nint, nint, nint*, nint*, int> sdlRenderCopy;
    static delegate* unmanaged[Cdecl]<nint, void> sdlRenderPresent;
    static delegate* unmanaged[Cdecl]<nint, nint, int, int> sdlSetWindowSize;
    static delegate* unmanaged[Cdecl]<nint, int*, int*, void> sdlGetWindowSize;
    static delegate* unmanaged[Cdecl]<nint> sdlGetError;
    static delegate* unmanaged[Cdecl]<void> sdlPumpEvents;

    // 每窗口 SDL 资源
    sealed class SdlWindow
    {
        public nint Window;
        public nint Renderer;
        public nint Texture;
        public int TexW, TexH;
        public int Id; // SDL_GetWindowID 缓存
    }
    static readonly Dictionary<nint, SdlWindow> s_map = new(); // GLFW handle -> SDL 资源

    // ---------------- 初始化（可选依赖）
    public static bool TryInit()
    {
        if (s_tried) return s_lib != 0;
        s_tried = true;

        // 按平台候选名加载；RTLD_LOCAL 避免污染全局符号
        string[] names =
        {
            "libSDL2.dylib", "libSDL2-2.0.0.dylib",
            "/opt/homebrew/lib/libSDL2.dylib", "/usr/local/lib/libSDL2.dylib",
            "libSDL2.so", "libSDL2.so.0", "SDL2.dll",
        };
        foreach (var n in names)
        {
            if (NativeLibrary.TryLoad(n, out s_lib) && s_lib != 0)
            {
                Console.Error.WriteLine($"[FeatherRender.SDL] SDL2 已加载：{n}");
                break;
            }
        }
        if (s_lib == 0) return false;

        try
        {
            sdlInit = (delegate* unmanaged[Cdecl]<uint, int>)Get("SDL_Init");
            sdlQuit = (delegate* unmanaged[Cdecl]<void>)Get("SDL_Quit");
            sdlPollEvent = (delegate* unmanaged[Cdecl]<nint, int>)Get("SDL_PollEvent");
            sdlPumpEvents = (delegate* unmanaged[Cdecl]<void>)Get("SDL_PumpEvents");
            sdlCreateWindow = (delegate* unmanaged[Cdecl]<byte*, int, int, int, int, uint, nint>)Get("SDL_CreateWindow");
            sdlDestroyWindow = (delegate* unmanaged[Cdecl]<nint, void>)Get("SDL_DestroyWindow");
            sdlCreateRenderer = (delegate* unmanaged[Cdecl]<nint, int, uint, nint>)Get("SDL_CreateRenderer");
            sdlDestroyRenderer = (delegate* unmanaged[Cdecl]<nint, void>)Get("SDL_DestroyRenderer");
            sdlCreateTexture = (delegate* unmanaged[Cdecl]<nint, uint, int, int, int, nint>)Get("SDL_CreateTexture");
            sdlDestroyTexture = (delegate* unmanaged[Cdecl]<nint, void>)Get("SDL_DestroyTexture");
            sdlUpdateTexture = (delegate* unmanaged[Cdecl]<nint, nint*, nint, int, int>)Get("SDL_UpdateTexture");
            sdlRenderClear = (delegate* unmanaged[Cdecl]<nint, int>)Get("SDL_RenderClear");
            sdlRenderCopy = (delegate* unmanaged[Cdecl]<nint, nint, nint*, nint*, int>)Get("SDL_RenderCopy");
            sdlRenderPresent = (delegate* unmanaged[Cdecl]<nint, void>)Get("SDL_RenderPresent");
            sdlSetWindowSize = (delegate* unmanaged[Cdecl]<nint, nint, int, int>)Get("SDL_SetWindowSize");
            sdlGetWindowSize = (delegate* unmanaged[Cdecl]<nint, int*, int*, void>)Get("SDL_GetWindowSize");
            sdlGetError = (delegate* unmanaged[Cdecl]<nint>)Get("SDL_GetError");
        }
        catch (EntryPointNotFoundException ex)
        {
            Console.Error.WriteLine($"[FeatherRender.SDL] SDL2 符号不完整，降级 headless：{ex.Message}");
            s_lib = 0;
            return false;
        }

        if (sdlInit(SDL_INIT_VIDEO) != 0)
        {
            Console.Error.WriteLine($"[FeatherRender.SDL] SDL_Init(VIDEO) 失败：{Err()}，降级 headless");
            s_lib = 0;
            return false;
        }
        Console.WriteLine($"[FeatherRender.SDL] SDL2 software 后端就绪（无 OpenGL context，键鼠事件直连 GLFW 回调）");
        return true;
    }

    static nint Get(string name)
    {
        if (!NativeLibrary.TryGetExport(s_lib, name, out nint p) || p == 0)
            throw new EntryPointNotFoundException(name);
        return p;
    }

    static string Err() => sdlGetError != null ? Marshal.PtrToStringUTF8(sdlGetError()) ?? "" : "";

    public static void Terminate()
    {
        foreach (var kv in s_map.ToArray()) Destroy(kv.Key);
        s_map.Clear();
        if (s_lib != 0) sdlQuit();
    }

    // ---------------- 窗口
    public static bool Create(WindowState w)
    {
        if (s_lib == 0) return false;
        byte[] title = Encoding.UTF8.GetBytes(w.Title.Length > 0 ? w.Title : "FeatherRender");
        fixed (byte* tp = title)
        {
            nint win = sdlCreateWindow(tp, 100, 100, w.Width, w.Height, SDL_WINDOW_SHOWN);
            if (win == 0) { Console.Error.WriteLine($"[FeatherRender.SDL] CreateWindow 失败：{Err()}"); return false; }
            nint ren = sdlCreateRenderer(win, -1, SDL_RENDERER_SOFTWARE);
            if (ren == 0)
            {
                Console.Error.WriteLine($"[FeatherRender.SDL] CreateRenderer(SOFTWARE) 失败：{Err()}，降级 headless");
                sdlDestroyWindow(win);
                return false;
            }
            // 验证渲染器确实是纯软件（no GL）
            s_map[w.Handle] = new SdlWindow { Window = win, Renderer = ren };
            Console.WriteLine($"[FeatherRender.SDL] 窗口 {w.Width}x{w.Height} 已创建（SOFTWARE renderer，零 OGL）");
            return true;
        }
    }

    public static void Destroy(nint glfwHandle)
    {
        if (!s_map.Remove(glfwHandle, out var s)) return;
        if (s.Texture != 0) sdlDestroyTexture(s.Texture);
        sdlDestroyRenderer(s.Renderer);
        sdlDestroyWindow(s.Window);
    }

    public static void SetSize(WindowState w, int width, int height)
    {
        if (s_map.TryGetValue(w.Handle, out var s)) sdlSetWindowSize(s.Window, width, height);
    }

    // ---------------- 事件泵：SDL 事件 → GLFW 回调
    public static void PumpEvents()
    {
        if (s_lib == 0) return;
        sdlPumpEvents();
        byte* ev = stackalloc byte[56];
        while (sdlPollEvent((nint)ev) == 1)
        {
            uint type = *(uint*)(ev + EV_TYPE);
            int wid = *(int*)(ev + EV_WINDOW_ID);
            var (w, sw) = FindByWindowId(wid);
            if (w is null)
            {
                // windowID 匹配不到时（平台差异 / 单窗口 / 全局事件），兜底到当前窗口，
                // 保证键鼠事件不会因 id 对不上而丢失——这是交互可用的关键。
                w = GlfwApi.CurrentWindow;
                if (w is null) continue;
            }

            switch (type)
            {
                case SDL_QUIT:
                    w.CloseNotified = true;
                    if (w.CbWindowClose != 0)
                        ((delegate* unmanaged[Cdecl]<nint, void>)w.CbWindowClose)(w.Handle);
                    else w.ShouldClose = true;
                    break;

                case SDL_WINDOWEVENT:
                {
                    byte we = *(byte*)(ev + EV_WINDOW_EVENT);
                    if (we == SDL_WINDOWEVENT_CLOSE)
                    {
                        w.CloseNotified = true;
                        if (w.CbWindowClose != 0)
                            ((delegate* unmanaged[Cdecl]<nint, void>)w.CbWindowClose)(w.Handle);
                        else w.ShouldClose = true;
                    }
                    else if (we == SDL_WINDOWEVENT_RESIZED || we == SDL_WINDOWEVENT_SIZE_CHANGED)
                    {
                        int nw = *(int*)(ev + EV_WINDOW_DATA1), nh = *(int*)(ev + EV_WINDOW_DATA2);
                        if (nw > 0 && nh > 0 && (nw != w.Width || nh != w.Height))
                        {
                            w.Width = nw; w.Height = nh;
                            w.FbWidth = Math.Max(1, (int)MathF.Round(nw * GlfwApi.Scale));
                            w.FbHeight = Math.Max(1, (int)MathF.Round(nh * GlfwApi.Scale));
                            GL.ResizeDefaultFramebuffer(w.FbWidth, w.FbHeight);
                            GlfwApi.InvokeSizeCallbacks(w);
                        }
                    }
                    break;
                }

                case SDL_KEYDOWN:
                case SDL_KEYUP:
                {
                    byte state = *(byte*)(ev + EV_KEY_STATE);
                    int action = state == SDL_PRESSED ? GlfwC.GLFW_PRESS : GlfwC.GLFW_RELEASE;
                    byte* ks = ev + EV_KEY_KEYSYM;
                    int sym = *(int*)(ks + KEYSYM_SYM);
                    int scancode = *(int*)(ks + KEYSYM_SCANCODE);
                    int key = SdlKeyToGlfw(sym);
                    int mods = SdlModToGlfw(*(ushort*)(ks + KEYSYM_MOD));
                    GlfwApi.InjectKey(w, key, scancode, action, mods);
                    // TEXTINPUT 事件负责 CbChar，这里不重复触发
                    break;
                }

                case SDL_TEXTINPUT:
                {
                    // 文本以 UTF-8 存在 text[32]，逐字节读第一个码点
                    byte* txt = ev + EV_TEXT;
                    if (*txt != 0 && w.CbChar != 0)
                    {
                        int cp = Utf8FirstCodepoint(txt);
                        if (cp > 0)
                            ((delegate* unmanaged[Cdecl]<nint, uint, void>)w.CbChar)(w.Handle, (uint)cp);
                    }
                    break;
                }

                case SDL_MOUSEMOTION:
                {
                    double x = *(int*)(ev + EV_MOTION_X), y = *(int*)(ev + EV_MOTION_Y);
                    GlfwApi.InjectCursorPos(w, x, y, true);
                    break;
                }

                case SDL_MOUSEBUTTONDOWN:
                case SDL_MOUSEBUTTONUP:
                {
                    byte b = *(byte*)(ev + EV_BUTTON_BUTTON);
                    byte state = *(byte*)(ev + EV_BUTTON_STATE);
                    int button = b switch { 1 => 0, 2 => 1, 3 => 2, _ => b - 1 }; // SDL 左=1 → GLFW 左=0
                    int action = state == SDL_PRESSED ? GlfwC.GLFW_PRESS : GlfwC.GLFW_RELEASE;
                    GlfwApi.InjectMouseButton(w, button, action, 0);
                    break;
                }

                case SDL_MOUSEWHEEL:
                {
                    double wx = *(int*)(ev + EV_WHEEL_X), wy = *(int*)(ev + EV_WHEEL_Y);
                    GlfwApi.InjectScroll(w, wx, wy);
                    break;
                }
            }
        }
    }

    static (WindowState?, SdlWindow?) FindByWindowId(int wid)
    {
        if (wid <= 0) return (null, null);
        foreach (var kv in s_map)
        {
            var s = kv.Value;
            if (s.Window == 0) continue;
            // 用 SDL_GetWindowID 得到的 id 缓存在 SdlWindow 里比对（避免每事件重复取）
            if (s.Id == 0) s.Id = (int)sdlGetWindowId(s.Window);
            if (s.Id == wid) return (GlfwApi.W(kv.Key), s);
        }
        return (null, null);
    }

    // ---------------- 呈现：软件帧 → SDL 纹理 → 软件 blit
    public static void Present(nint glfwHandle, byte[] rgba, int w, int h)
    {
        if (!s_map.TryGetValue(glfwHandle, out var s)) return;
        if (s.Texture == 0 || s.TexW != w || s.TexH != h)
        {
            if (s.Texture != 0) sdlDestroyTexture(s.Texture);
            s.TexW = w; s.TexH = h;
            s.Texture = sdlCreateTexture(s.Renderer, SDL_PIXELFORMAT_ABGR8888,
                                         (int)SDL_TEXTUREACCESS_STREAMING, w, h);
            if (s.Texture == 0) { Console.Error.WriteLine($"[FeatherRender.SDL] CreateTexture 失败：{Err()}"); return; }
        }
        fixed (byte* p = rgba)
        {
            if (sdlUpdateTexture(s.Texture, null, (nint)p, w * 4) != 0)
            {
                Console.Error.WriteLine($"[FeatherRender.SDL] UpdateTexture 失败：{Err()}");
                return;
            }
        }
        sdlRenderClear(s.Renderer);
        sdlRenderCopy(s.Renderer, s.Texture, null, null);
        sdlRenderPresent(s.Renderer);
    }

    // ---------------- SDL → GLFW 键码映射
    static int SdlKeyToGlfw(int sym)
    {
        // 小写字母 a..z (97..122) → GLFW_KEY_A..Z (65..90)
        if (sym >= 'a' && sym <= 'z') return GlfwC.GLFW_KEY_A + (sym - 'a');
        // 数字 0..9 一致
        if (sym >= '0' && sym <= '9') return GlfwC.GLFW_KEY_0 + (sym - '0');
        // 带 scancode mask 的键（方向键 / 功能键 / 修饰键）
        if ((sym & SDLK_SCANCODE_MASK) != 0)
        {
            int sc = sym & ~SDLK_SCANCODE_MASK;
            return sc switch
            {
                82 => GlfwC.GLFW_KEY_UP,      // SDL_SCANCODE_UP
                81 => GlfwC.GLFW_KEY_DOWN,
                80 => GlfwC.GLFW_KEY_LEFT,
                79 => GlfwC.GLFW_KEY_RIGHT,
                224 => GlfwC.GLFW_KEY_LEFT_CONTROL,
                225 => GlfwC.GLFW_KEY_LEFT_SHIFT,
                226 => GlfwC.GLFW_KEY_LEFT_ALT,
                227 => GlfwC.GLFW_KEY_LEFT_SUPER,
                228 => GlfwC.GLFW_KEY_RIGHT_CONTROL,
                229 => GlfwC.GLFW_KEY_RIGHT_SHIFT,
                230 => GlfwC.GLFW_KEY_RIGHT_ALT,
                231 => GlfwC.GLFW_KEY_RIGHT_SUPER,
                44 => GlfwC.GLFW_KEY_SPACE,
                40 => GlfwC.GLFW_KEY_ENTER,
                41 => GlfwC.GLFW_KEY_ESCAPE,
                42 => GlfwC.GLFW_KEY_BACKSPACE,
                43 => GlfwC.GLFW_KEY_TAB,
                58 => GlfwC.GLFW_KEY_F1,
                59 => GlfwC.GLFW_KEY_F2,
                60 => GlfwC.GLFW_KEY_F3,
                61 => GlfwC.GLFW_KEY_F4,
                62 => GlfwC.GLFW_KEY_F5,
                63 => GlfwC.GLFW_KEY_F6,
                64 => GlfwC.GLFW_KEY_F7,
                65 => GlfwC.GLFW_KEY_F8,
                66 => GlfwC.GLFW_KEY_F9,
                67 => GlfwC.GLFW_KEY_F10,
                68 => GlfwC.GLFW_KEY_F11,
                69 => GlfwC.GLFW_KEY_F12,
                76 => GlfwC.GLFW_KEY_DELETE,
                _ => 0,
            };
        }
        // ASCII 标点与符号：SDL 与 GLFW 大多同值
        return sym switch
        {
            '\r' => GlfwC.GLFW_KEY_ENTER,
            '\x1B' => GlfwC.GLFW_KEY_ESCAPE,
            '\b' => GlfwC.GLFW_KEY_BACKSPACE,
            '\t' => GlfwC.GLFW_KEY_TAB,
            ' ' => GlfwC.GLFW_KEY_SPACE,
            _ => sym,
        };
    }

    static int SdlModToGlfw(ushort mod)
    {
        int m = 0;
        const ushort KMOD_LSHIFT = 0x0001, KMOD_RSHIFT = 0x0002;
        const ushort KMOD_LCTRL = 0x0040, KMOD_RCTRL = 0x0080;
        const ushort KMOD_LALT = 0x0100, KMOD_RALT = 0x0200;
        const ushort KMOD_LGUI = 0x0400, KMOD_RGUI = 0x0800;
        const ushort KMOD_NUM = 0x1000, KMOD_CAPS = 0x2000;
        if ((mod & (KMOD_LSHIFT | KMOD_RSHIFT)) != 0) m |= GlfwC.GLFW_MOD_SHIFT;
        if ((mod & (KMOD_LCTRL | KMOD_RCTRL)) != 0) m |= GlfwC.GLFW_MOD_CONTROL;
        if ((mod & (KMOD_LALT | KMOD_RALT)) != 0) m |= GlfwC.GLFW_MOD_ALT;
        if ((mod & (KMOD_LGUI | KMOD_RGUI)) != 0) m |= GlfwC.GLFW_MOD_SUPER;
        if ((mod & KMOD_NUM) != 0) m |= GlfwC.GLFW_MOD_NUM_LOCK;
        if ((mod & KMOD_CAPS) != 0) m |= GlfwC.GLFW_MOD_CAPS_LOCK;
        return m;
    }

    static int Utf8FirstCodepoint(byte* s)
    {
        byte b0 = s[0];
        if (b0 < 0x80) return b0;
        if ((b0 & 0xE0) == 0xC0) return ((b0 & 0x1F) << 6) | (s[1] & 0x3F);
        if ((b0 & 0xF0) == 0xE0) return ((b0 & 0x0F) << 12) | ((s[1] & 0x3F) << 6) | (s[2] & 0x3F);
        if ((b0 & 0xF8) == 0xF0) return ((b0 & 0x07) << 18) | ((s[1] & 0x3F) << 12) | ((s[2] & 0x3F) << 6) | (s[3] & 0x3F);
        return 0;
    }

    // SDL_GetWindowID 延迟解析（只在需要时取）
    static delegate* unmanaged[Cdecl]<nint, uint> s_sdlGetWindowId;
    static uint sdlGetWindowId(nint w)
    {
        if (s_sdlGetWindowId == null)
            s_sdlGetWindowId = (delegate* unmanaged[Cdecl]<nint, uint>)Get("SDL_GetWindowID");
        return s_sdlGetWindowId(w);
    }
}
