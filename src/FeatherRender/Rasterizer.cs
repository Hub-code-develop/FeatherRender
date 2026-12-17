// SPDX-License-Identifier: MIT
using FeatherRender.Glsl;
using static FeatherRender.GL;

namespace FeatherRender;

/// <summary>
/// 软件光栅化管线：顶点着色器 → 三角形装配 →（简单近平面剔除）→ 视口变换 → 光栅化 →
/// 深度测试 → 片元着色器 → 混合 → 写帧缓冲。全部为托管 C#，没有任何原生调用。
/// </summary>
internal static unsafe class Rasterizer
{
    private static readonly ExecContext s_vs = new();
    private static readonly ExecContext s_fs = new();

    private static float[] s_clip = new float[4];      // 每顶点裁剪空间坐标 xyzw
    private static Value[] s_vOut = [];                // 每顶点输出 varying
    private static Value[] s_zero = [];

    public static void Draw(uint mode, int first, int count, nint indexOffset, uint indexType, int instanceCount,
        bool indexed, LinkedProgramData data, FramebufferObject fb, VertexArrayObject vao, int baseVertex = 0)
    {
        GL.SyncUniformBlocks(data);
        var vs = data.Vertex;
        var fs = data.Fragment;
        var colorBuf = GL.ResolveColor(fb);
        var depthBuf = GL.ResolveDepth(fb);
        int fbW = GL.FbWidth(fb), fbH = GL.FbHeight(fb);
        if (colorBuf is null && depthBuf is null) { GL.SetError(GL.GL_INVALID_FRAMEBUFFER_OPERATION); return; }

        byte[]? elem = null;
        int elemSize = 0;
        if (indexed)
        {
            var eb = GL.s_buffers.GetValueOrDefault(vao.ElementBuffer);
            if (eb is null) { GL.SetError(GL.GL_INVALID_OPERATION); return; }
            elem = eb.Data;
            elemSize = indexType == GL.GL_UNSIGNED_BYTE ? 1 : indexType == GL.GL_UNSIGNED_SHORT ? 2 : 4;
            if (indexOffset + (nint)count * elemSize > elem.Length) { GL.SetError(GL.GL_INVALID_VALUE); return; }
        }

        int numOut = vs.OutputTypes.Length;
        if (s_clip.Length < count * 4) s_clip = new float[count * 4];
        if (s_vOut.Length < count * Math.Max(1, numOut)) s_vOut = new Value[count * Math.Max(1, numOut)];

        s_vs.Outputs = new Value[Math.Max(1, numOut)];
        s_vs.Uniforms = data.VertexUniformValues;
        s_vs.TextureUnits = GL.s_textureUnits;

        s_fs.Outputs = new Value[Math.Max(1, fs.OutputTypes.Length)];
        s_fs.Inputs = new Value[Math.Max(1, fs.InputTypes.Length)];
        s_fs.Uniforms = data.FragmentUniformValues;
        s_fs.TextureUnits = GL.s_textureUnits;
        if (s_zero.Length < fs.InputTypes.Length) s_zero = new Value[Math.Max(1, fs.InputTypes.Length)];

        for (int instance = 0; instance < instanceCount; instance++)
        {
            // ---- 顶点阶段
            for (int v = 0; v < count; v++)
            {
                int vertexIndex;
                int vertexId;
                if (indexed)
                {
                    vertexIndex = ReadIndex(elem!, (int)indexOffset + v * elemSize, elemSize) + baseVertex;
                    vertexId = vertexIndex;
                }
                else
                {
                    vertexIndex = first + v;
                    vertexId = first + v;
                }

                FetchAttributes(data, vao, vertexIndex, instance, s_vs);
                s_vs.PrepareInvocation(vs);
                Array.Clear(s_vs.Outputs, 0, Math.Max(1, numOut));
                s_vs.GlPosition = Value.Vec4(0f, 0f, 0f, 1f);
                s_vs.VertexId = vertexId;
                s_vs.InstanceId = instance;

                vs.Main.Exec(s_vs);

                int c = v * 4;
                s_clip[c] = s_vs.GlPosition.F[0];
                s_clip[c + 1] = s_vs.GlPosition.F[1];
                s_clip[c + 2] = s_vs.GlPosition.F[2];
                s_clip[c + 3] = s_vs.GlPosition.F[3];
                for (int k = 0; k < numOut; k++) s_vOut[v * numOut + k] = s_vs.Outputs[k];
            }

            // ---- 图元装配
            if (count < 3) continue;
            switch (mode)
            {
                case GL.GL_TRIANGLES:
                    for (int i = 0; i + 2 < count; i += 3)
                        DrawTriangle(i, i + 1, i + 2, data, numOut, colorBuf, depthBuf, fbW, fbH);
                    break;
                case GL.GL_TRIANGLE_STRIP:
                    for (int i = 0; i + 2 < count; i++)
                    {
                        if ((i & 1) == 0) DrawTriangle(i, i + 1, i + 2, data, numOut, colorBuf, depthBuf, fbW, fbH);
                        else DrawTriangle(i + 1, i, i + 2, data, numOut, colorBuf, depthBuf, fbW, fbH);
                    }
                    break;
                case GL.GL_TRIANGLE_FAN:
                    for (int i = 1; i + 1 < count; i++)
                        DrawTriangle(0, i, i + 1, data, numOut, colorBuf, depthBuf, fbW, fbH);
                    break;
            }
        }
    }

    private static int ReadIndex(byte[] data, int offset, int size) => size switch
    {
        1 => data[offset],
        2 => data[offset] | (data[offset + 1] << 8),
        _ => data[offset] | (data[offset + 1] << 8) | (data[offset + 2] << 16) | (data[offset + 3] << 24),
    };

    // ------------------------------------------------------------ 顶点属性

    private static int TypeSize(uint type) => type switch
    {
        GL.GL_BYTE or GL.GL_UNSIGNED_BYTE => 1,
        GL.GL_SHORT or GL.GL_UNSIGNED_SHORT => 2,
        _ => 4,
    };

    private static float ReadComponent(byte[] data, int offset, uint type, bool normalized)
    {
        switch (type)
        {
            case GL.GL_FLOAT:
                return BitConverter.Int32BitsToSingle(data[offset] | (data[offset + 1] << 8) | (data[offset + 2] << 16) | (data[offset + 3] << 24));
            case GL.GL_BYTE:
            {
                sbyte v = (sbyte)data[offset];
                return normalized ? MathF.Max(v / 127f, -1f) : v;
            }
            case GL.GL_UNSIGNED_BYTE:
                return normalized ? data[offset] / 255f : data[offset];
            case GL.GL_SHORT:
            {
                short v = (short)(data[offset] | (data[offset + 1] << 8));
                return normalized ? MathF.Max(v / 32767f, -1f) : v;
            }
            case GL.GL_UNSIGNED_SHORT:
            {
                ushort v = (ushort)(data[offset] | (data[offset + 1] << 8));
                return normalized ? v / 65535f : v;
            }
            case GL.GL_INT:
                return data[offset] | (data[offset + 1] << 8) | (data[offset + 2] << 16) | (data[offset + 3] << 24);
            case GL.GL_UNSIGNED_INT:
                return (uint)(data[offset] | (data[offset + 1] << 8) | (data[offset + 2] << 16) | (data[offset + 3] << 24));
            default:
                return 0f;
        }
    }

    private static void FetchAttributes(LinkedProgramData data, VertexArrayObject vao, int vertexIndex, int instanceIndex, ExecContext ctx)
    {
        var unit = data.Vertex;
        int inputLen = Math.Max(16, unit.InputTypes.Length);
        if (ctx.Inputs.Length < inputLen) ctx.Inputs = new Value[inputLen];
        for (int i = 0; i < ctx.Inputs.Length; i++) ctx.Inputs[i] = Value.Vec4(0f, 0f, 0f, 1f);

        for (int loc = 0; loc < GL.MaxAttribs; loc++)
        {
            int k = data.AttribSlotMap[loc];
            if (k < 0) continue;
            var vtype = unit.InputTypes[k];
            ref readonly var a = ref vao.Attribs[loc];
            uint bufId = a.UsesBinding ? vao.Bindings[a.Binding].Buffer : a.Buffer;
            if (!a.Enabled || bufId == 0) continue;
            var buf = GL.s_buffers.GetValueOrDefault(bufId);
            if (buf is null || buf.Data.Length == 0) continue;

            int divisor = vao.Divisors[loc];
            int elemIndex = divisor == 0 ? vertexIndex : instanceIndex / divisor;
            if (elemIndex < 0) continue;

            int compSize = TypeSize(a.Type);
            int bindStride = a.UsesBinding ? vao.Bindings[a.Binding].Stride : a.Stride;
            nint bindOffset = a.UsesBinding ? vao.Bindings[a.Binding].Offset + a.Offset : a.Offset;
            int stride = bindStride != 0 ? bindStride : compSize * a.Size;
            long offset = (long)bindOffset + (long)elemIndex * stride;
            if (offset < 0 || offset + compSize * a.Size > buf.Data.Length) continue;

            Span<float> c = stackalloc float[4];
            c[0] = 0f; c[1] = 0f; c[2] = 0f; c[3] = 1f;
            for (int i = 0; i < a.Size && i < 4; i++)
                c[i] = ReadComponent(buf.Data, (int)offset + i * compSize, a.Type, a.Normalized);

            var raw = Value.Vec4(c[0], c[1], c[2], c[3]);
            ctx.Inputs[k] = Value.Coerce(raw, vtype);
        }
    }

    // ------------------------------------------------------------ 三角形光栅化

    private static void DrawTriangle(int i0, int i1, int i2, LinkedProgramData data, int numOut,
        byte[]? colorBuf, float[]? depthBuf, int fbW, int fbH)
    {
        int c0 = i0 * 4, c1 = i1 * 4, c2 = i2 * 4;
        float w0 = s_clip[c0 + 3], w1 = s_clip[c1 + 3], w2 = s_clip[c2 + 3];
        // 尚未实现真正的裁剪平面裁剪：只要有一个顶点在相机背后就整片丢弃
        if (w0 <= 1e-7f || w1 <= 1e-7f || w2 <= 1e-7f) return;

        float vx = GL.s_viewport[0], vy = GL.s_viewport[1], vw = GL.s_viewport[2], vh = GL.s_viewport[3];

        Span<float> sx = stackalloc float[3];
        Span<float> sy = stackalloc float[3];
        Span<float> sz = stackalloc float[3];
        Span<float> winv = stackalloc float[3];
        Span<int> vi = stackalloc int[3];

        sx[0] = vx + (s_clip[c0] / w0 + 1f) * 0.5f * vw;
        sy[0] = vy + (s_clip[c0 + 1] / w0 + 1f) * 0.5f * vh;
        sz[0] = DepthMap(s_clip[c0 + 2] / w0);
        sx[1] = vx + (s_clip[c1] / w1 + 1f) * 0.5f * vw;
        sy[1] = vy + (s_clip[c1 + 1] / w1 + 1f) * 0.5f * vh;
        sz[1] = DepthMap(s_clip[c1 + 2] / w1);
        sx[2] = vx + (s_clip[c2] / w2 + 1f) * 0.5f * vw;
        sy[2] = vy + (s_clip[c2 + 1] / w2 + 1f) * 0.5f * vh;
        sz[2] = DepthMap(s_clip[c2 + 2] / w2);
        winv[0] = 1f / w0; winv[1] = 1f / w1; winv[2] = 1f / w2;
        vi[0] = i0; vi[1] = i1; vi[2] = i2;

        float area = (sx[1] - sx[0]) * (sy[2] - sy[0]) - (sx[2] - sx[0]) * (sy[1] - sy[0]);
        if (MathF.Abs(area) < 1e-9f) return;

        bool ccw = area > 0f;
        bool front = GL.s_frontFace == GL.GL_CCW ? ccw : !ccw;
        if (GL.s_caps[1]) // GL_CULL_FACE
        {
            bool cull = GL.s_cullFace == GL.GL_FRONT_AND_BACK
                || (GL.s_cullFace == GL.GL_FRONT && front)
                || (GL.s_cullFace == GL.GL_BACK && !front);
            if (cull) return;
        }

        // 统一成面积为正的绕序，后面的重心坐标只在 b>=0 时有效
        if (!ccw)
        {
            (sx[1], sx[2]) = (sx[2], sx[1]);
            (sy[1], sy[2]) = (sy[2], sy[1]);
            (sz[1], sz[2]) = (sz[2], sz[1]);
            (winv[1], winv[2]) = (winv[2], winv[1]);
            (vi[1], vi[2]) = (vi[2], vi[1]);
            area = -area;
        }

        // 边界：帧缓冲 ∩ 视口 ∩（可选）裁剪矩形
        int minX = Math.Max(0, (int)MathF.Floor(MathF.Min(sx[0], MathF.Min(sx[1], sx[2]))));
        int maxX = Math.Min(fbW - 1, (int)MathF.Ceiling(MathF.Max(sx[0], MathF.Max(sx[1], sx[2]))));
        int minY = Math.Max(0, (int)MathF.Floor(MathF.Min(sy[0], MathF.Min(sy[1], sy[2]))));
        int maxY = Math.Min(fbH - 1, (int)MathF.Ceiling(MathF.Max(sy[0], MathF.Max(sy[1], sy[2]))));
        minX = Math.Max(minX, (int)vx); maxX = Math.Min(maxX, (int)(vx + vw) - 1);
        minY = Math.Max(minY, (int)vy); maxY = Math.Min(maxY, (int)(vy + vh) - 1);
        if (ScissorEnabled())
        {
            var sc = ScissorRect();
            minX = Math.Max(minX, sc.X); maxX = Math.Min(maxX, sc.X + sc.W - 1);
            minY = Math.Max(minY, sc.Y); maxY = Math.Min(maxY, sc.Y + sc.H - 1);
        }
        if (minX > maxX || minY > maxY) return;

        var vs = data.Vertex;
        var fs = data.Fragment;
        float invArea = 1f / area;

        for (int py = minY; py <= maxY; py++)
        {
            float cy = py + 0.5f;
            for (int px = minX; px <= maxX; px++)
            {
                float cx = px + 0.5f;
                float b0 = ((sy[1] - sy[2]) * (cx - sx[2]) + (sx[2] - sx[1]) * (cy - sy[2])) * invArea;
                float b1 = ((sy[2] - sy[0]) * (cx - sx[2]) + (sx[0] - sx[2]) * (cy - sy[2])) * invArea;
                float b2 = 1f - b0 - b1;
                if (b0 < -1e-6f || b1 < -1e-6f || b2 < -1e-6f) continue;

                float depth = b0 * sz[0] + b1 * sz[1] + b2 * sz[2];
                int pi = py * fbW + px;

                if (depthBuf is not null && GL.s_caps[0]) // GL_DEPTH_TEST
                {
                    if (!DepthPass(GL.s_depthFunc, depth, depthBuf[pi])) continue;
                }

                // 透视校正插值
                float denom = b0 * winv[0] + b1 * winv[1] + b2 * winv[2];
                float invDenom = denom > 0f ? 1f / denom : 0f;

                for (int j = 0; j < fs.InputTypes.Length; j++)
                {
                    int k = data.FragmentInputMap[j];
                    var t = fs.InputTypes[j];
                    if (k < 0 || k >= numOut) { s_fs.Inputs[j] = Value.Zero(t); continue; }
                    var a = s_vOut[vi[0] * numOut + k];
                    var b = s_vOut[vi[1] * numOut + k];
                    var c = s_vOut[vi[2] * numOut + k];
                    if (GlslOps.IsIntType(t) || t == VType.Bool)
                    {
                        s_fs.Inputs[j] = c; // 整型 varying 不做插值，取最后一个顶点
                        continue;
                    }
                    var r = default(Value);
                    r.Type = t;
                    int n = Value.CountOf(t);
                    float k0 = b0 * winv[0] * invDenom, k1 = b1 * winv[1] * invDenom, k2 = b2 * winv[2] * invDenom;
                    for (int comp = 0; comp < n; comp++) r.F[comp] = k0 * a.F[comp] + k1 * b.F[comp] + k2 * c.F[comp];
                    s_fs.Inputs[j] = r;
                }

                s_fs.PrepareInvocation(fs);
                Array.Clear(s_fs.Outputs, 0, s_fs.Outputs.Length);
                s_fs.FragCoord = Value.Vec4(cx, cy, depth, denom);
                fs.Main.Exec(s_fs);

                if (s_fs.Discarded) continue; // discard：不写颜色也不写深度

                if (fs.OutputTypes.Length > 0 && fs.OutputTypes[0] != VType.Void && colorBuf is not null)
                {
                    var oc = s_fs.Outputs[0];
                    Span<float> src = stackalloc float[4];
                    src[0] = Math.Clamp(oc.F[0], 0f, 1f); src[1] = Math.Clamp(oc.F[1], 0f, 1f);
                    src[2] = Math.Clamp(oc.F[2], 0f, 1f); src[3] = Math.Clamp(oc.F[3], 0f, 1f);
                    WriteColor(colorBuf, pi, src);
                }

                if (depthBuf is not null && GL.s_caps[0] && GL.s_depthMask) depthBuf[pi] = depth;
            }
        }
    }

    private static float DepthMap(float ndcZ)
    {
        float z = ndcZ * 0.5f + 0.5f;
        return GL.s_depthNear + z * (GL.s_depthFar - GL.s_depthNear);
    }

    private static bool DepthPass(uint func, float src, float dst) => func switch
    {
        GL.GL_NEVER => false,
        GL.GL_LESS => src < dst,
        GL.GL_EQUAL => src == dst,
        GL.GL_LEQUAL => src <= dst,
        GL.GL_GREATER => src > dst,
        GL.GL_NOTEQUAL => src != dst,
        GL.GL_GEQUAL => src >= dst,
        _ => true,
    };

    // ------------------------------------------------------------ 颜色写入与混合

    private static void WriteColor(byte[] colorBuf, int pi, ReadOnlySpan<float> src)
    {
        int o = pi * 4;
        if (!GL.s_caps[2]) // GL_BLEND 关闭
        {
            if (GL.s_colorMask[0]) colorBuf[o] = GL.ToByte(src[0]);
            if (GL.s_colorMask[1]) colorBuf[o + 1] = GL.ToByte(src[1]);
            if (GL.s_colorMask[2]) colorBuf[o + 2] = GL.ToByte(src[2]);
            if (GL.s_colorMask[3]) colorBuf[o + 3] = GL.ToByte(src[3]);
            return;
        }

        Span<float> dst = stackalloc float[4];
        dst[0] = colorBuf[o] / 255f; dst[1] = colorBuf[o + 1] / 255f;
        dst[2] = colorBuf[o + 2] / 255f; dst[3] = colorBuf[o + 3] / 255f;

        Span<float> res = stackalloc float[4];
        for (int ch = 0; ch < 4; ch++)
        {
            uint sf = ch < 3 ? GL.s_blendSrcRgb : GL.s_blendSrcAlpha;
            uint df = ch < 3 ? GL.s_blendDstRgb : GL.s_blendDstAlpha;
            float s = src[ch], d = dst[ch];
            float fs = BlendFactor(sf, src, dst, ch);
            float fd = BlendFactor(df, src, dst, ch);
            res[ch] = GL.s_blendEquation switch
            {
                GL.GL_FUNC_SUBTRACT => s * fs - d * fd,
                GL.GL_FUNC_REVERSE_SUBTRACT => d * fd - s * fs,
                _ => s * fs + d * fd,
            };
            res[ch] = Math.Clamp(res[ch], 0f, 1f);
        }

        if (GL.s_colorMask[0]) colorBuf[o] = GL.ToByte(res[0]);
        if (GL.s_colorMask[1]) colorBuf[o + 1] = GL.ToByte(res[1]);
        if (GL.s_colorMask[2]) colorBuf[o + 2] = GL.ToByte(res[2]);
        if (GL.s_colorMask[3]) colorBuf[o + 3] = GL.ToByte(res[3]);
    }

    private static float BlendFactor(uint mode, ReadOnlySpan<float> s, ReadOnlySpan<float> d, int ch) => mode switch
    {
        GL.GL_ZERO => 0f,
        GL.GL_ONE => 1f,
        GL.GL_SRC_COLOR => s[ch],
        GL.GL_ONE_MINUS_SRC_COLOR => 1f - s[ch],
        GL.GL_SRC_ALPHA => s[3],
        GL.GL_ONE_MINUS_SRC_ALPHA => 1f - s[3],
        GL.GL_DST_ALPHA => d[3],
        GL.GL_ONE_MINUS_DST_ALPHA => 1f - d[3],
        GL.GL_DST_COLOR => d[ch],
        GL.GL_ONE_MINUS_DST_COLOR => 1f - d[ch],
        GL.GL_SRC_ALPHA_SATURATE => ch < 3 ? MathF.Min(s[3], 1f - d[3]) : 1f,
        _ => 1f,
    };
}
