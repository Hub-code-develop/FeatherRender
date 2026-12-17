// SPDX-License-Identifier: MIT
namespace FeatherRender;

/// <summary>
/// 给宿主 / 窗口层（假 GLFW、呈现后端、自动化测试）用的默认帧缓冲入口。
/// OpenGL 本身没有“呈现”概念，这些接口只做尺寸查询、读回首帧缓冲像素、改变默认帧缓冲尺寸。
/// </summary>
public static partial class GL
{
    /// <summary>宿主窗口层最近呈现的帧号（假 GLFW 在 swap 时写入）。</summary>
    public static int HostFrameSerial;

    /// <summary>默认帧缓冲当前尺寸（像素）。</summary>
    public static (int Width, int Height) DefaultFramebufferSize
    {
        get
        {
            EnsureInitialized();
            return (s_defaultFramebuffer.Width, s_defaultFramebuffer.Height);
        }
    }

    /// <summary>
    /// 把默认帧缓冲（行 0 在底部，RGBA8）拷贝成自上而下的 RGBA8：行 0 是图像顶部，方便直接显示 / 写图片。
    /// 写入 <paramref name="destination"/> 的前 Width*Height*4 字节；缓冲区不够时只写能放下的完整行。
    /// </summary>
    public static void ReadDefaultFramebufferTopDown(Span<byte> destination)
    {
        EnsureInitialized();
        var fb = s_defaultFramebuffer;
        if (fb.Color is null) return;
        int w = fb.Width, h = fb.Height;
        for (int y = 0; y < h; y++)
        {
            int dst = y * w * 4;
            if (dst + w * 4 > destination.Length) break;
            fb.Color.AsSpan((h - 1 - y) * w * 4, w * 4).CopyTo(destination.Slice(dst, w * 4));
        }
    }

    /// <summary>
    /// 改变默认帧缓冲尺寸（像窗口被缩放）：保留全部 GL 对象，只重建默认帧缓冲的颜色 / 深度数组，
    /// 左下角重合区域内容保留。视口由调用者按 GL 语义自行 <c>glViewport</c> 调整。
    /// </summary>
    public static void ResizeDefaultFramebuffer(int width, int height)
    {
        EnsureInitialized();
        if (width <= 0 || height <= 0) return;
        var fb = s_defaultFramebuffer;
        if (fb.Width == width && fb.Height == height) return;

        var color = new byte[width * height * 4];
        var depth = new float[width * height];
        if (fb.Color is not null)
        {
            int cw = Math.Min(width, fb.Width), ch = Math.Min(height, fb.Height);
            for (int y = 0; y < ch; y++)
            {
                fb.Color.AsSpan(y * fb.Width * 4, cw * 4).CopyTo(color.AsSpan(y * width * 4, cw * 4));
                fb.Depth.AsSpan(y * fb.Width, cw).CopyTo(depth.AsSpan(y * width, cw));
            }
        }
        fb.Color = color;
        fb.Depth = depth;
        fb.Width = width;
        fb.Height = height;
    }
}
