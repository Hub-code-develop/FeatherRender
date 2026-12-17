// SPDX-License-Identifier: MIT
using System.Runtime.InteropServices;
using FeatherRender.Glsl;

namespace FeatherRender;

// GL.State.cs —— 常量 / 上下文状态 / 缓冲·VAO·纹理·帧缓冲
// GL.Shader.cs —— 着色器 / 程序 / uniform / UBO 回填
// GL.Draw.cs   —— 绘制、清屏、像素读取
// GL.Modern.cs —— GL 4.5：DSA / buffer storage / UBO / sync / PBO / blit（本文件）
// GL.Debug.cs  —— KHR_debug

public static unsafe partial class GL
{
    // ---------------------------------------------------------------- DSA：创建命名对象

    public static void glCreateBuffers(int n, Span<uint> buffers)
    {
        for (int i = 0; i < n; i++)
        {
            uint id = s_nextBuffer++;
            s_buffers[id] = new BufferObject();
            buffers[i] = id;
        }
    }

    public static void glCreateFramebuffers(int n, Span<uint> framebuffers)
    {
        for (int i = 0; i < n; i++)
        {
            uint id = s_nextFramebuffer++;
            s_framebuffers[id] = new FramebufferObject();
            framebuffers[i] = id;
        }
    }

    public static void glCreateRenderbuffers(int n, Span<uint> renderbuffers)
    {
        for (int i = 0; i < n; i++)
        {
            uint id = s_nextRenderbuffer++;
            s_renderbuffers[id] = new RenderbufferObject();
            renderbuffers[i] = id;
        }
    }

    public static void glCreateTextures(uint target, int n, Span<uint> textures)
    {
        for (int i = 0; i < n; i++)
        {
            uint id = s_nextTexture++;
            s_textures[id] = new TextureObject();
            textures[i] = id;
        }
    }

    private static BufferObject? GetBuffer(uint id) => id == 0 ? null : s_buffers.GetValueOrDefault(id);

    // ---------------------------------------------------------------- buffer storage / DSA 读写

    public static void glBufferStorage(uint target, nint size, ReadOnlySpan<byte> data, uint flags)
    {
        var buf = BoundBuffer(target);
        if (buf is null) { SetError(GL_INVALID_OPERATION); return; }
        SetStorage(buf, size, data, flags);
    }

    public static void glNamedBufferStorage(uint buffer, nint size, ReadOnlySpan<byte> data, uint flags)
    {
        var buf = GetBuffer(buffer);
        if (buf is null) { SetError(GL_INVALID_OPERATION); return; }
        SetStorage(buf, size, data, flags);
    }

    private static void SetStorage(BufferObject buf, nint size, ReadOnlySpan<byte> data, uint flags)
    {
        if (buf.Immutable || size < 0 || data.Length > size) { SetError(GL_INVALID_VALUE); return; }
        buf.Data = new byte[size];
        data.CopyTo(buf.Data);
        buf.Immutable = true; // GL_DYNAMIC_STORAGE_BIT 允许 subData 更新，这里统一允许
    }

    public static void glNamedBufferData(uint buffer, nint size, ReadOnlySpan<byte> data, uint usage)
    {
        var buf = GetBuffer(buffer);
        if (buf is null) { SetError(GL_INVALID_OPERATION); return; }
        if (buf.Immutable) { SetError(GL_INVALID_OPERATION); return; }
        if (size < 0 || data.Length > size) { SetError(GL_INVALID_VALUE); return; }
        buf.Data = new byte[size];
        data.CopyTo(buf.Data);
    }

    public static void glNamedBufferSubData(uint buffer, nint offset, nint size, ReadOnlySpan<byte> data)
    {
        var buf = GetBuffer(buffer);
        if (buf is null) { SetError(GL_INVALID_OPERATION); return; }
        if (offset < 0 || size < 0 || offset + size > buf.Data.Length || data.Length > size) { SetError(GL_INVALID_VALUE); return; }
        data[..(int)size].CopyTo(buf.Data.AsSpan((int)offset));
    }

    public static void glGetNamedBufferSubData(uint buffer, nint offset, nint size, Span<byte> data)
    {
        var buf = GetBuffer(buffer);
        if (buf is null) { SetError(GL_INVALID_OPERATION); return; }
        if (offset < 0 || size < 0 || offset + size > buf.Data.Length) { SetError(GL_INVALID_VALUE); return; }
        buf.Data.AsSpan((int)offset, (int)Math.Min(size, data.Length)).CopyTo(data);
    }

    public static void glCopyNamedBufferSubData(uint readBuffer, uint writeBuffer, nint readOffset, nint writeOffset, nint size)
    {
        var src = GetBuffer(readBuffer);
        var dst = GetBuffer(writeBuffer);
        if (src is null || dst is null) { SetError(GL_INVALID_OPERATION); return; }
        if (readOffset < 0 || writeOffset < 0 || size < 0 ||
            readOffset + size > src.Data.Length || writeOffset + size > dst.Data.Length)
        { SetError(GL_INVALID_VALUE); return; }
        src.Data.AsSpan((int)readOffset, (int)size).CopyTo(dst.Data.AsSpan((int)writeOffset));
    }

    public static void glGetBufferParameteriv(uint target, uint pname, Span<int> values)
    {
        if (values.Length == 0) return;
        var buf = BoundBuffer(target);
        values[0] = (int)(pname switch
        {
            0x8764 => (uint)(buf?.Size ?? 0),      // GL_BUFFER_SIZE
            0x8765 => buf is null ? 0u : (buf.Immutable ? 0x88D4u : GL_DYNAMIC_DRAW), // GL_BUFFER_USAGE
            _ => 0u,
        });
    }

    // ---------------------------------------------------------------- PBO：映射

    private static void* MapBuffer(BufferObject? buf, nint offset, nint length, uint access)
    {
        if (buf is null) { SetError(GL_INVALID_OPERATION); return null; }
        if (offset < 0 || length < 0 || offset + length > buf.Data.Length) { SetError(GL_INVALID_VALUE); return null; }
        if (buf.Mapped)
        {
            // 同一 buffer 重复映射：沿用已有固定地址
            return (void*)buf.Pin.AddrOfPinnedObject();
        }
        buf.Pin = GCHandle.Alloc(buf.Data, GCHandleType.Pinned);
        buf.Mapped = true;
        return (void*)(buf.Pin.AddrOfPinnedObject() + (int)offset);
    }

    private static byte UnmapBuffer(BufferObject? buf)
    {
        if (buf is null || !buf.Mapped) { SetError(GL_INVALID_OPERATION); return 0; }
        if (buf.Pin.IsAllocated) buf.Pin.Free();
        buf.Mapped = false;
        return 1; // GL_TRUE：映射期间数据未被破坏
    }

    public static void* glMapBufferRange(uint target, nint offset, nint length, uint access)
        => MapBuffer(BoundBuffer(target), offset, length, access);

    public static void* glMapNamedBufferRange(uint buffer, nint offset, nint length, uint access)
        => MapBuffer(GetBuffer(buffer), offset, length, access);

    public static void* glMapBuffer(uint target, uint access)
    {
        var buf = BoundBuffer(target);
        return MapBuffer(buf, 0, buf?.Size ?? 0, access);
    }

    public static void* glMapNamedBuffer(uint buffer, uint access)
    {
        var buf = GetBuffer(buffer);
        return MapBuffer(buf, 0, buf?.Size ?? 0, access);
    }

    public static byte glFlushMappedBufferRange(uint target, nint offset, nint length) => 1;
    public static byte glFlushMappedNamedBufferRange(uint buffer, nint offset, nint length) => 1;
    public static byte glUnmapBuffer(uint target) => UnmapBuffer(BoundBuffer(target));
    public static byte glUnmapNamedBuffer(uint buffer) => UnmapBuffer(GetBuffer(buffer));

    // ----------------------------------------------------------------顶点格式（ARB_vertex_attrib_binding）

    public static void glBindVertexBuffer(uint bindingindex, uint buffer, nint offset, int stride)
    {
        if (bindingindex >= MaxVertexBufferBindings) { SetError(GL_INVALID_VALUE); return; }
        if (buffer != 0 && !s_buffers.ContainsKey(buffer)) { SetError(GL_INVALID_OPERATION); return; }
        CurrentVao.Bindings[(int)bindingindex] = new BindingInfo { Buffer = buffer, Offset = offset, Stride = stride };
    }

    public static void glVertexAttribBinding(uint attribindex, uint bindingindex)
    {
        if (attribindex >= MaxAttribs || bindingindex >= MaxVertexBufferBindings) { SetError(GL_INVALID_VALUE); return; }
        CurrentVao.Attribs[(int)attribindex].Binding = (int)bindingindex;
        CurrentVao.Attribs[(int)attribindex].UsesBinding = true;
    }

    public static void glVertexAttribFormat(uint attribindex, int size, uint type, byte normalized, uint relativeoffset)
        => SetAttribFormat(attribindex, size, type, normalized != 0, (nint)relativeoffset, false);

    public static void glVertexAttribIFormat(uint attribindex, int size, uint type, uint relativeoffset)
        => SetAttribFormat(attribindex, size, type, false, (nint)relativeoffset, true);

    private static void SetAttribFormat(uint attribindex, int size, uint type, bool normalized, nint offset, bool integer)
    {
        if (attribindex >= MaxAttribs || size is < 1 or > 4) { SetError(GL_INVALID_VALUE); return; }
        if (type is not (GL_BYTE or GL_UNSIGNED_BYTE or GL_SHORT or GL_UNSIGNED_SHORT or GL_INT or GL_UNSIGNED_INT or GL_FLOAT))
        { SetError(GL_INVALID_ENUM); return; }
        ref var a = ref CurrentVao.Attribs[(int)attribindex];
        a.Enabled = true;
        a.Size = size; a.Type = type; a.Normalized = normalized; a.Integer = integer;
        a.Offset = offset; a.Buffer = 0; a.UsesBinding = true;
    }

    // ----------------------------------------------------------------命名帧缓冲 / blit

    public static void glNamedFramebufferTexture(uint framebuffer, uint attachment, uint texture, int level)
    {
        if (level != 0) { SetError(GL_INVALID_VALUE); return; }
        var fb = GetFramebuffer(framebuffer);
        var tex = texture == 0 ? null : s_textures.GetValueOrDefault(texture);
        if (texture != 0 && tex is null) { SetError(GL_INVALID_OPERATION); return; }
        switch (attachment)
        {
            case GL_COLOR_ATTACHMENT0: fb.ColorTexture = tex; fb.ColorRenderbuffer = null; break;
            case GL_DEPTH_ATTACHMENT: fb.DepthTexture = tex; fb.DepthRenderbuffer = null; break;
            default: SetError(GL_INVALID_ENUM); break;
        }
    }

    public static void glNamedFramebufferRenderbuffer(uint framebuffer, uint attachment, uint renderbuffertarget, uint renderbuffer)
    {
        var fb = GetFramebuffer(framebuffer);
        var rb = renderbuffer == 0 ? null : s_renderbuffers.GetValueOrDefault(renderbuffer);
        if (renderbuffer != 0 && rb is null) { SetError(GL_INVALID_OPERATION); return; }
        switch (attachment)
        {
            case GL_COLOR_ATTACHMENT0: fb.ColorRenderbuffer = rb; fb.ColorTexture = null; break;
            case GL_DEPTH_ATTACHMENT: fb.DepthRenderbuffer = rb; fb.DepthTexture = null; break;
            default: SetError(GL_INVALID_ENUM); break;
        }
    }

    public static uint glCheckNamedFramebufferStatus(uint framebuffer, uint target) => CheckFb(GetFramebuffer(framebuffer));

    private static uint CheckFb(FramebufferObject fb)
    {
        if (ReferenceEquals(fb, s_defaultFramebuffer)) return GL_FRAMEBUFFER_COMPLETE;
        bool hasColor = fb.ColorTexture is not null || fb.ColorRenderbuffer is not null;
        bool hasDepth = fb.DepthTexture is not null || fb.DepthRenderbuffer is not null;
        if (!hasColor && !hasDepth) return GL_FRAMEBUFFER_INCOMPLETE_MISSING_ATTACHMENT;
        if (hasColor && !(fb.ColorTexture is not null ? fb.ColorTexture.Allocated : fb.ColorRenderbuffer!.Allocated))
            return GL_FRAMEBUFFER_INCOMPLETE_ATTACHMENT;
        if (hasDepth && !(fb.DepthTexture is not null ? fb.DepthTexture.Allocated : fb.DepthRenderbuffer!.Allocated))
            return GL_FRAMEBUFFER_INCOMPLETE_ATTACHMENT;
        return GL_FRAMEBUFFER_COMPLETE;
    }

    public static void glBlitFramebuffer(int srcX0, int srcY0, int srcX1, int srcY1,
        int dstX0, int dstY0, int dstX1, int dstY1, uint mask, uint filter)
        => Blit(CurrentReadFramebuffer, CurrentDrawFramebuffer, srcX0, srcY0, srcX1, srcY1, dstX0, dstY0, dstX1, dstY1, mask);

    public static void glBlitNamedFramebuffer(uint readFramebuffer, uint drawFramebuffer,
        int srcX0, int srcY0, int srcX1, int srcY1,
        int dstX0, int dstY0, int dstX1, int dstY1, uint mask, uint filter)
        => Blit(GetFramebuffer(readFramebuffer), GetFramebuffer(drawFramebuffer),
            srcX0, srcY0, srcX1, srcY1, dstX0, dstY0, dstX1, dstY1, mask);

    private static void Blit(FramebufferObject src, FramebufferObject dst,
        int sx0, int sy0, int sx1, int sy1, int dx0, int dy0, int dx1, int dy1, uint mask)
    {
        int sw = FbWidth(src), sh = FbHeight(src), dw = FbWidth(dst), dh = FbHeight(dst);
        int rx0 = Math.Clamp(Math.Min(sx0, sx1), 0, sw), rx1 = Math.Clamp(Math.Max(sx0, sx1), 0, sw);
        int ry0 = Math.Clamp(Math.Min(sy0, sy1), 0, sh), ry1 = Math.Clamp(Math.Max(sy0, sy1), 0, sh);
        int ox0 = Math.Clamp(Math.Min(dx0, dx1), 0, dw), ox1 = Math.Clamp(Math.Max(dx0, dx1), 0, dw);
        int oy0 = Math.Clamp(Math.Min(dy0, dy1), 0, dh), oy1 = Math.Clamp(Math.Max(dy0, dy1), 0, dh);
        int ow = ox1 - ox0, oh = oy1 - oy0, iw = rx1 - rx0, ih = ry1 - ry0;
        if (ow <= 0 || oh <= 0 || iw <= 0 || ih <= 0) return;

        byte[]? sc = ResolveColor(src), dc = ResolveColor(dst);
        if ((mask & GL_COLOR_BUFFER_BIT) != 0 && sc is not null && dc is not null)
        {
            for (int y = 0; y < oh; y++)
            {
                int sy = ry0 + Math.Min(ih - 1, y * ih / oh);
                for (int x = 0; x < ow; x++)
                {
                    int sx = rx0 + Math.Min(iw - 1, x * iw / ow);
                    int si = (sy * sw + sx) * 4, di = ((oy0 + y) * dw + ox0 + x) * 4;
                    if (si + 3 < sc.Length && di + 3 < dc.Length)
                    {
                        dc[di] = sc[si]; dc[di + 1] = sc[si + 1]; dc[di + 2] = sc[si + 2]; dc[di + 3] = sc[si + 3];
                    }
                }
            }
        }

        float[]? sd = ResolveDepth(src), dd = ResolveDepth(dst);
        if ((mask & GL_DEPTH_BUFFER_BIT) != 0 && sd is not null && dd is not null)
        {
            for (int y = 0; y < oh; y++)
            {
                int sy = ry0 + Math.Min(ih - 1, y * ih / oh);
                for (int x = 0; x < ow; x++)
                {
                    int sx = rx0 + Math.Min(iw - 1, x * iw / ow);
                    int si = sy * sw + sx, di = (oy0 + y) * dw + ox0 + x;
                    if (si < sd.Length && di < dd.Length) dd[di] = sd[si];
                }
            }
        }
    }

    // ---------------------------------------------------------------- UBO 查询与绑定

    public static int glGetUniformBlockIndex(uint program, string name)
        => s_programs.TryGetValue(program, out var p) && p.Data is not null && p.Data.BlockIndexByName.TryGetValue(name, out int i) ? i : -1;

    public static void glGetActiveUniformBlockiv(uint program, int blockIndex, uint pname, Span<int> values)
    {
        if (values.Length == 0) return;
        if (!s_programs.TryGetValue(program, out var p) || p.Data is null ||
            blockIndex < 0 || blockIndex >= p.Data.Blocks.Length) { SetError(GL_INVALID_VALUE); return; }
        var b = p.Data.Blocks[blockIndex];
        values[0] = pname switch
        {
            GL_UNIFORM_BLOCK_DATA_SIZE => b.Size,
            GL_UNIFORM_BLOCK_ACTIVE_UNIFORMS => b.UniformIndices.Length,
            GL_UNIFORM_BLOCK_BINDING => b.BindingPoint,
            _ => 0,
        };
    }

    public static string glGetActiveUniformBlockName(uint program, int blockIndex)
        => s_programs.TryGetValue(program, out var p) && p.Data is not null &&
           blockIndex >= 0 && blockIndex < p.Data.Blocks.Length ? p.Data.Blocks[blockIndex].Name : "";

    public static void glUniformBlockBinding(uint program, int blockIndex, uint bindingIndex)
    {
        if (!s_programs.TryGetValue(program, out var p) || p.Data is null ||
            blockIndex < 0 || blockIndex >= p.Data.Blocks.Length ||
            bindingIndex >= MaxUniformBufferBindings) { SetError(GL_INVALID_VALUE); return; }
        p.Data.Blocks[blockIndex].BindingPoint = (int)bindingIndex;
    }

    public static void glBindBufferBase(uint target, uint index, uint buffer)
    {
        if (target != GL_UNIFORM_BUFFER || index >= MaxUniformBufferBindings) { SetError(GL_INVALID_ENUM); return; }
        if (buffer != 0 && !s_buffers.ContainsKey(buffer)) { SetError(GL_INVALID_OPERATION); return; }
        s_uniformBufferBindings[(int)index] = buffer;
        s_uniformBufferOffsets[(int)index] = 0;
        s_uniformBufferSizes[(int)index] = buffer != 0 && s_buffers.TryGetValue(buffer, out var b) ? b.Data.Length : 0;
    }

    public static void glBindBufferRange(uint target, uint index, uint buffer, nint offset, nint size)
    {
        if (target != GL_UNIFORM_BUFFER || index >= MaxUniformBufferBindings) { SetError(GL_INVALID_ENUM); return; }
        if (buffer != 0 && !s_buffers.ContainsKey(buffer)) { SetError(GL_INVALID_OPERATION); return; }
        if (offset < 0 || size < 0) { SetError(GL_INVALID_VALUE); return; }
        s_uniformBufferBindings[(int)index] = buffer;
        s_uniformBufferOffsets[(int)index] = buffer == 0 ? 0 : offset;
        s_uniformBufferSizes[(int)index] = buffer == 0 ? 0 : size;
    }

    public static int glGetUniformIndex(uint program, string name)
        => s_programs.TryGetValue(program, out var p) && p.Data is not null &&
           p.Data.UniformBlockLayout.TryGetValue(name, out var info) ? info.OffsetIndex : -1;

    public static int glGetActiveUniformsiv(uint program, int uniformIndex, uint pname)
    {
        if (!s_programs.TryGetValue(program, out var p) || p.Data is null ||
            uniformIndex < 0 || uniformIndex >= p.Data.UniformNames.Length) { SetError(GL_INVALID_VALUE); return 0; }
        string name = p.Data.UniformNames[uniformIndex];
        if (!p.Data.UniformBlockLayout.TryGetValue(name, out var info)) return 0;
        return pname switch
        {
            GL_UNIFORM_OFFSET => info.Offset,
            GL_UNIFORM_SIZE => 1,
            GL_UNIFORM_TYPE => (int)TypeToGl(p.Data.UniformTypes[uniformIndex]),
            _ => 0,
        };
    }

    private static uint TypeToGl(VType t) => t switch
    {
        VType.Float => 0x1406, VType.Vec2 => 0x8B50, VType.Vec3 => 0x8B51, VType.Vec4 => 0x8B52,
        VType.Int => 0x1404, VType.IVec2 => 0x8B53, VType.IVec3 => 0x8B54, VType.IVec4 => 0x8B55,
        VType.Bool => 0x8B56, VType.Mat2 => 0x8B5A, VType.Mat3 => 0x8B5B, VType.Mat4 => 0x8B5C,
        VType.Sampler2D => 0x8B5E,
        _ => 0,
    };

    // ---------------------------------------------------------------- sync 对象

    public static nint glFenceSync(uint condition, uint flags)
    {
        if (condition != GL_SYNC_GPU_COMMANDS_COMPLETE) { SetError(GL_INVALID_ENUM); return 0; }
        uint id = s_nextSync++;
        s_syncObjects[id] = new SyncObject();
        return (nint)id;
    }

    public static byte glIsSync(nint sync) => s_syncObjects.ContainsKey((uint)sync) ? (byte)1 : (byte)0;

    public static void glDeleteSync(nint sync) => s_syncObjects.Remove((uint)sync);

    public static uint glClientWaitSync(nint sync, uint flags, ulong timeout)
        => s_syncObjects.ContainsKey((uint)sync) ? GL_ALREADY_SIGNALED : GL_WAIT_FAILED;

    public static void glGetSynciv(nint sync, uint pname, int bufSize, Span<int> values)
    {
        if (values.Length == 0) return;
        values[0] = (int)(pname switch
        {
            0x9118 => 0x9117u,           // GL_SYNC_TYPE
            0x9119 => GL_ALREADY_SIGNALED, // GL_SYNC_STATUS = SIGNALED
            0x911A => 1u,                // GL_SYNC_CONDITION 满足
            _ => 0u,
        });
    }

    // ---------------------------------------------------------------- 其它 MC 常用状态入口

    public static void glDrawBuffer(uint buf) { }
    public static void glDrawBuffers(int n, ReadOnlySpan<uint> bufs) { }
    public static void glReadBuffer(uint src) { }
    public static void glPolygonMode(uint face, uint mode) { }
    public static void glPolygonOffset(float factor, float units) { }
    public static void glLogicOp(uint opcode) { }
    public static void glTexBuffer(uint target, uint internalformat, uint buffer) { }
    public static void glGenerateTextureMipmap(uint texture) { }

    public static void glGetTexLevelParameteriv(uint target, int level, uint pname, Span<int> values)
    {
        if (values.Length == 0) return;
        var tex = BoundTexture(target);
        values[0] = pname switch
        {
            0x1000 => tex?.Width ?? 0,  // GL_TEXTURE_WIDTH
            0x1001 => tex?.Height ?? 0, // GL_TEXTURE_HEIGHT
            0x1003 => 1,                // GL_TEXTURE_COMPONENTS
            _ => 0,
        };
    }

    private sealed class QueryObject
    {
        public bool Active;
        public uint Result;
    }

    private static readonly Dictionary<uint, QueryObject> s_queries = new();
    private static uint s_nextQuery = 1;
    private static QueryObject? s_activeQuery;

    public static void glGenQueries(int n, Span<uint> ids)
    {
        for (int i = 0; i < n; i++)
        {
            uint id = s_nextQuery++;
            s_queries[id] = new QueryObject();
            ids[i] = id;
        }
    }

    public static void glDeleteQueries(ReadOnlySpan<uint> ids)
    {
        foreach (uint id in ids) s_queries.Remove(id);
    }

    public static void glBeginQuery(uint target, uint id)
    {
        if (s_queries.TryGetValue(id, out var q)) { q.Active = true; s_activeQuery = q; }
    }

    public static void glEndQuery(uint target)
    {
        if (s_activeQuery is not null) { s_activeQuery.Active = false; s_activeQuery = null; }
    }

    public static void glGetQueryObjectiv(uint id, uint pname, Span<int> values)
    {
        if (values.Length == 0) return;
        s_queries.TryGetValue(id, out var q);
        values[0] = pname switch
        {
            GL_QUERY_RESULT => (int)(q?.Result ?? 0),
            GL_QUERY_RESULT_AVAILABLE => 1,
            _ => 0,
        };
    }

    public static void glGetQueryObjecti64v(uint id, uint pname, Span<long> values)
    {
        if (values.Length == 0) return;
        s_queries.TryGetValue(id, out var q);
        values[0] = pname switch
        {
            GL_QUERY_RESULT => q?.Result ?? 0,
            GL_QUERY_RESULT_AVAILABLE => 1,
            _ => 0,
        };
    }
}
