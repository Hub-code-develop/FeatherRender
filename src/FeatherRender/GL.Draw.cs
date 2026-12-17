// SPDX-License-Identifier: MIT

namespace FeatherRender;

public static partial class GL
{
    // ---------------------------------------------------------------- 帧缓冲解析

    internal static byte[]? ResolveColor(FramebufferObject fb) =>
        fb.Color ?? fb.ColorTexture?.Pixels ?? fb.ColorRenderbuffer?.Color;

    internal static float[]? ResolveDepth(FramebufferObject fb) =>
        fb.Depth ?? fb.DepthRenderbuffer?.Depth;

    internal static int FbWidth(FramebufferObject fb) =>
        fb.ColorTexture?.Width ?? fb.ColorRenderbuffer?.Width ?? fb.DepthRenderbuffer?.Width ?? fb.DepthTexture?.Width ?? fb.Width;

    internal static int FbHeight(FramebufferObject fb) =>
        fb.ColorTexture?.Height ?? fb.ColorRenderbuffer?.Height ?? fb.DepthRenderbuffer?.Height ?? fb.DepthTexture?.Height ?? fb.Height;

    internal static bool FramebufferIsComplete(FramebufferObject fb)
    {
        if (ReferenceEquals(fb, s_defaultFramebuffer)) return true;
        bool hasColor = fb.ColorTexture is not null || fb.ColorRenderbuffer is not null;
        bool hasDepth = fb.DepthRenderbuffer is not null || fb.DepthTexture is not null;
        if (!hasColor && !hasDepth) return false;
        if (fb.ColorTexture is not null && !fb.ColorTexture.Allocated) return false;
        if (fb.ColorRenderbuffer is not null && !fb.ColorRenderbuffer.Allocated) return false;
        if (fb.DepthRenderbuffer is not null && !fb.DepthRenderbuffer.Allocated) return false;
        return true;
    }

    // ---------------------------------------------------------------- 清屏

    public static void glClear(uint mask)
    {
        EnsureInitialized();
        var fb = CurrentDrawFramebuffer;
        if (!FramebufferIsComplete(fb)) { SetError(GL_INVALID_FRAMEBUFFER_OPERATION); return; }
        int w = FbWidth(fb), h = FbHeight(fb);
        var color = ResolveColor(fb);
        var depth = ResolveDepth(fb);

        int x0 = 0, y0 = 0, x1 = w, y1 = h;
        if (s_scissorTest)
        {
            x0 = Math.Clamp(s_scissor[0], 0, w); y0 = Math.Clamp(s_scissor[1], 0, h);
            x1 = Math.Clamp(s_scissor[0] + s_scissor[2], 0, w); y1 = Math.Clamp(s_scissor[1] + s_scissor[3], 0, h);
        }

        bool clearColor = (mask & GL_COLOR_BUFFER_BIT) != 0 && color is not null;
        bool clearDepth = (mask & GL_DEPTH_BUFFER_BIT) != 0 && depth is not null;
        if (!clearColor && !clearDepth) return;

        byte cr = ToByte(s_clearColor[0]), cg = ToByte(s_clearColor[1]), cb = ToByte(s_clearColor[2]), ca = ToByte(s_clearColor[3]);
        float dz = (float)s_clearDepth;

        for (int y = y0; y < y1; y++)
        {
            int row = y * w;
            for (int x = x0; x < x1; x++)
            {
                int i = row + x;
                if (clearColor)
                {
                    if (s_colorMask[0]) color![i * 4] = cr;
                    if (s_colorMask[1]) color![i * 4 + 1] = cg;
                    if (s_colorMask[2]) color![i * 4 + 2] = cb;
                    if (s_colorMask[3]) color![i * 4 + 3] = ca;
                }
                if (clearDepth && s_depthMask) depth![i] = dz;
            }
        }
    }

    internal static byte ToByte(float v)
    {
        if (v <= 0f) return 0;
        if (v >= 1f) return 255;
        return (byte)(v * 255f + 0.5f);
    }

    // ---------------------------------------------------------------- 读取像素

    /// <summary>从当前读帧缓冲读回 RGBA8 像素（行 0 为底部，与 OpenGL 坐标一致）。</summary>
    public static void glReadPixels(int x, int y, int width, int height, uint format, uint type, Span<byte> pixels)
    {
        EnsureInitialized();
        var fb = CurrentReadFramebuffer;
        if (!FramebufferIsComplete(fb)) { SetError(GL_INVALID_FRAMEBUFFER_OPERATION); return; }
        if (format != GL_RGBA || type != GL_UNSIGNED_BYTE) { SetError(GL_INVALID_ENUM); return; }
        var color = ResolveColor(fb);
        if (color is null) { SetError(GL_INVALID_OPERATION); return; }
        int w = FbWidth(fb), h = FbHeight(fb);
        if (x < 0 || y < 0 || width < 0 || height < 0 || x + width > w || y + height > h) { SetError(GL_INVALID_VALUE); return; }
        if (pixels.Length < width * height * 4) { SetError(GL_INVALID_VALUE); return; }

        for (int row = 0; row < height; row++)
        {
            int src = ((y + row) * w + x) * 4;
            color.AsSpan(src, width * 4).CopyTo(pixels.Slice(row * width * 4, width * 4));
        }
    }

    /// <summary>从默认帧缓冲读回像素的便捷方法（等待 glFinish 无实际意义，直接同步读取）。</summary>
    public static byte[] glReadPixels(int x, int y, int width, int height)
    {
        var buf = new byte[width * height * 4];
        glReadPixels(x, y, width, height, GL_RGBA, GL_UNSIGNED_BYTE, buf);
        return buf;
    }

    // ---------------------------------------------------------------- 绘制

    public static void glDrawArrays(uint mode, int first, int count)
    {
        if (first < 0 || count < 0) { SetError(GL_INVALID_VALUE); return; }
        Draw(mode, first, count, 0, 0, 1, indexed: false);
    }

    public static void glDrawArraysInstanced(uint mode, int first, int count, int instancecount)
    {
        if (first < 0 || count < 0 || instancecount < 0) { SetError(GL_INVALID_VALUE); return; }
        Draw(mode, first, count, 0, 0, instancecount, indexed: false);
    }

    public static void glDrawElements(uint mode, int count, uint type, nint offset)
    {
        if (count < 0) { SetError(GL_INVALID_VALUE); return; }
        Draw(mode, 0, count, offset, type, 1, indexed: true);
    }

    public static void glDrawElementsInstanced(uint mode, int count, uint type, nint offset, int instancecount)
    {
        if (count < 0 || instancecount < 0) { SetError(GL_INVALID_VALUE); return; }
        Draw(mode, 0, count, offset, type, instancecount, indexed: true);
    }

    public static void glDrawElementsBaseVertex(uint mode, int count, uint type, nint offset, int baseVertex)
    {
        if (count < 0) { SetError(GL_INVALID_VALUE); return; }
        Draw(mode, 0, count, offset, type, 1, indexed: true, baseVertex);
    }

    public static void glDrawElementsInstancedBaseVertex(uint mode, int count, uint type, nint offset, int instancecount, int baseVertex)
    {
        if (count < 0 || instancecount < 0) { SetError(GL_INVALID_VALUE); return; }
        Draw(mode, 0, count, offset, type, instancecount, indexed: true, baseVertex);
    }

    public static void glDrawRangeElements(uint mode, uint start, uint end, int count, uint type, nint offset)
        => glDrawElements(mode, count, type, offset);

    private static void Draw(uint mode, int first, int count, nint indexOffset, uint indexType, int instanceCount, bool indexed, int baseVertex = 0)
    {
        EnsureInitialized();
        if (mode is not (GL_TRIANGLES or GL_TRIANGLE_STRIP or GL_TRIANGLE_FAN))
        {
            SetError(GL_INVALID_ENUM);
            return;
        }
        if (indexed && indexType is not (GL_UNSIGNED_BYTE or GL_UNSIGNED_SHORT or GL_UNSIGNED_INT))
        {
            SetError(GL_INVALID_ENUM);
            return;
        }
        if (indexOffset < 0) { SetError(GL_INVALID_VALUE); return; }

        var data = CurrentProgramData;
        if (data is null) { SetError(GL_INVALID_OPERATION); return; }
        var fb = CurrentDrawFramebuffer;
        if (!FramebufferIsComplete(fb)) { SetError(GL_INVALID_FRAMEBUFFER_OPERATION); return; }

        Rasterizer.Draw(mode, first, count, indexOffset, indexType, instanceCount, indexed, data, fb, CurrentVao, baseVertex);
    }
}
