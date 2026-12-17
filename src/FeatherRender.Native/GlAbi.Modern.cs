// SPDX-License-Identifier: MIT
using System.Runtime.InteropServices;

namespace FeatherRender.Native;

/// <summary>
/// GL 4.5 core + KHR_debug 扩展的 C ABI 适配器。
/// 签名必须与 Generated/GlExports.g.cs 的调用点一致；其余命令由 gen_gl_abi.py 自动补 stub。
/// </summary>
public static unsafe partial class GlAbi
{
    // ------------------------------------------------------------ DSA：创建对象

    public static void glCreateBuffers(int n, uint* buffers) => GL.glCreateBuffers(n, new Span<uint>(buffers, n));
    public static void glCreateFramebuffers(int n, uint* framebuffers) => GL.glCreateFramebuffers(n, new Span<uint>(framebuffers, n));
    public static void glCreateRenderbuffers(int n, uint* renderbuffers) => GL.glCreateRenderbuffers(n, new Span<uint>(renderbuffers, n));
    public static void glCreateTextures(uint target, int n, uint* textures) => GL.glCreateTextures(target, n, new Span<uint>(textures, n));

    // ------------------------------------------------------------ buffer storage / DSA 读写

    private static ReadOnlySpan<byte> Bytes(void* p, nint size)
        => p == null || size <= 0 ? ReadOnlySpan<byte>.Empty : new ReadOnlySpan<byte>(p, checked((int)size));

    public static void glBufferStorage(uint target, nint size, void* data, uint flags) => GL.glBufferStorage(target, size, Bytes(data, size), flags);
    public static void glNamedBufferStorage(uint buffer, nint size, void* data, uint flags) => GL.glNamedBufferStorage(buffer, size, Bytes(data, size), flags);
    public static void glNamedBufferData(uint buffer, nint size, void* data, uint usage) => GL.glNamedBufferData(buffer, size, Bytes(data, size), usage);

    public static void glNamedBufferSubData(uint buffer, nint offset, nint size, void* data)
        => GL.glNamedBufferSubData(buffer, offset, size, Bytes(data, size));

    public static void glGetNamedBufferSubData(uint buffer, nint offset, nint size, void* data)
    {
        if (data != null && size > 0) GL.glGetNamedBufferSubData(buffer, offset, size, new Span<byte>(data, checked((int)size)));
    }

    public static void glCopyNamedBufferSubData(uint readBuffer, uint writeBuffer, nint readOffset, nint writeOffset, nint size)
        => GL.glCopyNamedBufferSubData(readBuffer, writeBuffer, readOffset, writeOffset, size);

    public static void glGetBufferParameteriv(uint target, uint pname, int* values)
    {
        if (values != null) GL.glGetBufferParameteriv(target, pname, new Span<int>(values, 1));
    }

    // ------------------------------------------------------------ PBO 映射

    public static void* glMapBuffer(uint target, uint access) => GL.glMapBuffer(target, access);
    public static void* glMapNamedBuffer(uint buffer, uint access) => GL.glMapNamedBuffer(buffer, access);
    public static void* glMapBufferRange(uint target, nint offset, nint length, uint access) => GL.glMapBufferRange(target, offset, length, access);
    public static void* glMapNamedBufferRange(uint buffer, nint offset, nint length, uint access) => GL.glMapNamedBufferRange(buffer, offset, length, access);
    public static byte glFlushMappedBufferRange(uint target, nint offset, nint length) => GL.glFlushMappedBufferRange(target, offset, length);
    public static byte glFlushMappedNamedBufferRange(uint buffer, nint offset, nint length) => GL.glFlushMappedNamedBufferRange(buffer, offset, length);
    public static byte glUnmapBuffer(uint target) => GL.glUnmapBuffer(target);
    public static byte glUnmapNamedBuffer(uint buffer) => GL.glUnmapNamedBuffer(buffer);

    // ------------------------------------------------------------ vertex attrib binding

    public static void glBindVertexBuffer(uint bindingindex, uint buffer, nint offset, int stride)
        => GL.glBindVertexBuffer(bindingindex, buffer, offset, stride);

    public static void glVertexAttribBinding(uint attribindex, uint bindingindex) => GL.glVertexAttribBinding(attribindex, bindingindex);
    public static void glVertexAttribFormat(uint attribindex, int size, uint type, byte normalized, uint relativeoffset)
        => GL.glVertexAttribFormat(attribindex, size, type, normalized, relativeoffset);
    public static void glVertexAttribIFormat(uint attribindex, int size, uint type, uint relativeoffset)
        => GL.glVertexAttribIFormat(attribindex, size, type, relativeoffset);

    // ------------------------------------------------------------ 命名帧缓冲 / blit

    public static void glNamedFramebufferTexture(uint framebuffer, uint attachment, uint texture, int level)
        => GL.glNamedFramebufferTexture(framebuffer, attachment, texture, level);

    public static void glNamedFramebufferRenderbuffer(uint framebuffer, uint attachment, uint renderbuffertarget, uint renderbuffer)
        => GL.glNamedFramebufferRenderbuffer(framebuffer, attachment, renderbuffertarget, renderbuffer);

    public static uint glCheckNamedFramebufferStatus(uint framebuffer, uint target) => GL.glCheckNamedFramebufferStatus(framebuffer, target);

    public static void glBlitFramebuffer(int srcX0, int srcY0, int srcX1, int srcY1,
        int dstX0, int dstY0, int dstX1, int dstY1, uint mask, uint filter)
        => GL.glBlitFramebuffer(srcX0, srcY0, srcX1, srcY1, dstX0, dstY0, dstX1, dstY1, mask, filter);

    public static void glBlitNamedFramebuffer(uint readFramebuffer, uint drawFramebuffer,
        int srcX0, int srcY0, int srcX1, int srcY1,
        int dstX0, int dstY0, int dstX1, int dstY1, uint mask, uint filter)
        => GL.glBlitNamedFramebuffer(readFramebuffer, drawFramebuffer,
            srcX0, srcY0, srcX1, srcY1, dstX0, dstY0, dstX1, dstY1, mask, filter);

    // ------------------------------------------------------------ UBO

    public static uint glGetUniformBlockIndex(uint program, byte* uniformBlockName)
        => (uint)GL.glGetUniformBlockIndex(program, Utf8(uniformBlockName)); // -1 → GL_INVALID_INDEX (0xFFFFFFFF)

    public static void glGetActiveUniformBlockiv(uint program, uint uniformBlockIndex, uint pname, int* @params)
    {
        if (@params != null) GL.glGetActiveUniformBlockiv(program, (int)uniformBlockIndex, pname, new Span<int>(@params, 1));
    }

    public static void glGetActiveUniformBlockName(uint program, uint uniformBlockIndex, int bufSize, int* length, byte* uniformBlockName)
    {
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(GL.glGetActiveUniformBlockName(program, (int)uniformBlockIndex) + "\0");
        int n = uniformBlockName == null || bufSize <= 0 ? 0 : Math.Min(bytes.Length, bufSize);
        if (uniformBlockName != null && bufSize > 0)
        {
            for (int i = 0; i < n; i++) uniformBlockName[i] = bytes[i];
            uniformBlockName[n] = 0;
        }
        if (length != null) *length = n;
    }

    public static void glUniformBlockBinding(uint program, uint uniformBlockIndex, uint uniformBlockBinding)
        => GL.glUniformBlockBinding(program, (int)uniformBlockIndex, uniformBlockBinding);

    public static void glBindBufferBase(uint target, uint index, uint buffer) => GL.glBindBufferBase(target, index, buffer);
    public static void glBindBufferRange(uint target, uint index, uint buffer, nint offset, nint size)
        => GL.glBindBufferRange(target, index, buffer, offset, size);

    public static void glGetUniformIndices(uint program, int uniformCount, byte** uniformNames, uint* uniformIndices)
    {
        if (uniformIndices == null) return;
        for (int i = 0; i < uniformCount; i++)
            uniformIndices[i] = (uint)GL.glGetUniformIndex(program, Utf8(uniformNames[i]));
    }

    public static void glGetActiveUniformsiv(uint program, int uniformCount, uint* uniformIndices, uint pname, int* @params)
    {
        if (@params == null) return;
        for (int i = 0; i < uniformCount; i++)
            @params[i] = GL.glGetActiveUniformsiv(program, (int)uniformIndices[i], pname);
    }

    // ------------------------------------------------------------ sync

    public static nint glFenceSync(uint condition, uint flags) => GL.glFenceSync(condition, flags);
    public static byte glIsSync(nint sync) => GL.glIsSync(sync);
    public static void glDeleteSync(nint sync) => GL.glDeleteSync(sync);
    public static uint glClientWaitSync(nint sync, uint flags, ulong timeout) => GL.glClientWaitSync(sync, flags, timeout);

    public static void glGetSynciv(nint sync, uint pname, int count, int* length, int* values)
    {
        Span<int> tmp = stackalloc int[1];
        GL.glGetSynciv(sync, pname, 1, tmp);
        if (values != null && count > 0) values[0] = tmp[0];
        if (length != null) *length = 1;
    }

    // ------------------------------------------------------------ KHR_debug：回调与消息

    public static void glDebugMessageCallback(nint callback, void* userParam) => GL.glDebugMessageCallback(callback, userParam);
    public static void glDebugMessageCallbackARB(nint callback, void* userParam) => GL.glDebugMessageCallbackARB(callback, userParam);
    public static void glDebugMessageCallbackKHR(nint callback, void* userParam) => GL.glDebugMessageCallbackKHR(callback, userParam);

    private static void Control(uint source, uint type, uint severity, int count, uint* ids, byte enabled, int which)
    {
        Span<uint> empty = Span<uint>.Empty;
        switch (which)
        {
            case 0: GL.glDebugMessageControl(source, type, severity, count, empty, enabled); break;
            case 1: GL.glDebugMessageControlARB(source, type, severity, count, empty, enabled); break;
            default: GL.glDebugMessageControlKHR(source, type, severity, count, empty, enabled); break;
        }
    }

    public static void glDebugMessageControl(uint source, uint type, uint severity, int count, uint* ids, byte enabled)
        => Control(source, type, severity, count, ids, enabled, 0);
    public static void glDebugMessageControlARB(uint source, uint type, uint severity, int count, uint* ids, byte enabled)
        => Control(source, type, severity, count, ids, enabled, 1);
    public static void glDebugMessageControlKHR(uint source, uint type, uint severity, int count, uint* ids, byte enabled)
        => Control(source, type, severity, count, ids, enabled, 2);

    public static void glDebugMessageInsert(uint source, uint type, uint id, uint severity, int length, byte* buf)
        => GL.glDebugMessageInsert(source, type, id, severity, length, Utf8(buf, length));
    public static void glDebugMessageInsertARB(uint source, uint type, uint id, uint severity, int length, byte* buf)
        => GL.glDebugMessageInsertARB(source, type, id, severity, length, Utf8(buf, length));
    public static void glDebugMessageInsertKHR(uint source, uint type, uint id, uint severity, int length, byte* buf)
        => GL.glDebugMessageInsertKHR(source, type, id, severity, length, Utf8(buf, length));

    private static uint NoLog() => 0;
    public static uint glGetDebugMessageLog(uint count, int bufSize, uint* sources, uint* types, uint* ids, uint* severities, int* lengths, byte* messageLog) => NoLog();
    public static uint glGetDebugMessageLogARB(uint count, int bufSize, uint* sources, uint* types, uint* ids, uint* severities, int* lengths, byte* messageLog) => NoLog();
    public static uint glGetDebugMessageLogKHR(uint count, int bufSize, uint* sources, uint* types, uint* ids, uint* severities, int* lengths, byte* messageLog) => NoLog();

    // ------------------------------------------------------------ KHR_debug：group / label

    public static void glPushDebugGroup(uint source, uint id, int length, byte* message) => GL.glPushDebugGroup(source, id, length, Utf8(message, length));
    public static void glPopDebugGroup() => GL.glPopDebugGroup();
    public static void glPushDebugGroupKHR(uint source, uint id, int length, byte* message) => GL.glPushDebugGroupKHR(source, id, length, Utf8(message, length));
    public static void glPopDebugGroupKHR() => GL.glPopDebugGroupKHR();
    public static void glPushGroupMarkerEXT(int length, byte* message) => GL.glPushGroupMarkerEXT(length, Utf8(message, length));
    public static void glPopGroupMarkerEXT() => GL.glPopGroupMarkerEXT();
    public static void glInsertEventMarkerEXT(int length, byte* message) => GL.glInsertEventMarkerEXT(length, Utf8(message, length));

    public static void glObjectLabel(uint identifier, uint name, int length, byte* label) => GL.glObjectLabel(identifier, name, length, Utf8(label, length));
    public static void glObjectLabelKHR(uint identifier, uint name, int length, byte* label) => GL.glObjectLabelKHR(identifier, name, length, Utf8(label, length));
    public static void glLabelObjectEXT(uint type, uint @object, int length, byte* label) => GL.glLabelObjectEXT(type, @object, length, Utf8(label, length));

    private static void Label(uint identifier, uint name, int bufSize, int* length, byte* label, int which)
    {
        Span<int> len = stackalloc int[1];
        byte[] bytes = new byte[Math.Max(0, bufSize)];
        fixed (byte* p = bytes)
        {
            if (which == 0) GL.glGetObjectLabel(identifier, name, bufSize, len, new Span<byte>(p, bytes.Length));
            else if (which == 1) GL.glGetObjectLabelKHR(identifier, name, bufSize, len, new Span<byte>(p, bytes.Length));
            else GL.glGetObjectLabelEXT(identifier, name, bufSize, len, new Span<byte>(p, bytes.Length));
        }
        if (length != null) *length = len[0];
        if (label != null) Marshal.Copy(bytes, 0, (nint)label, bytes.Length);
    }

    public static void glGetObjectLabel(uint identifier, uint name, int bufSize, int* length, byte* label)
        => Label(identifier, name, bufSize, length, label, 0);
    public static void glGetObjectLabelKHR(uint identifier, uint name, int bufSize, int* length, byte* label)
        => Label(identifier, name, bufSize, length, label, 1);
    public static void glGetObjectLabelEXT(uint type, uint @object, int bufSize, int* length, byte* label)
        => Label(type, @object, bufSize, length, label, 2);

    public static void glObjectPtrLabel(void* ptr, int length, byte* label) => GL.glObjectPtrLabel((nint)ptr, length, Utf8(label, length));
    public static void glObjectPtrLabelKHR(void* ptr, int length, byte* label) => GL.glObjectPtrLabelKHR((nint)ptr, length, Utf8(label, length));

    private static void PtrLabel(void* ptr, int bufSize, int* length, byte* label, bool khr)
    {
        Span<int> len = stackalloc int[1];
        byte[] bytes = new byte[Math.Max(0, bufSize)];
        fixed (byte* p = bytes)
        {
            if (khr) GL.glGetObjectPtrLabelKHR((nint)ptr, bufSize, len, new Span<byte>(p, bytes.Length));
            else GL.glGetObjectPtrLabel((nint)ptr, bufSize, len, new Span<byte>(p, bytes.Length));
        }
        if (length != null) *length = len[0];
        if (label != null) Marshal.Copy(bytes, 0, (nint)label, bytes.Length);
    }

    public static void glGetObjectPtrLabel(void* ptr, int bufSize, int* length, byte* label) => PtrLabel(ptr, bufSize, length, label, false);
    public static void glGetObjectPtrLabelKHR(void* ptr, int bufSize, int* length, byte* label) => PtrLabel(ptr, bufSize, length, label, true);

    public static void glGetPointerv(uint pname, void** @params)
    {
        Span<nint> tmp = stackalloc nint[1];
        GL.glGetPointerv(pname, tmp);
        if (@params != null) @params[0] = (void*)tmp[0];
    }

    public static void glGetPointervKHR(uint pname, void** @params) => glGetPointerv(pname, @params);

    // ------------------------------------------------------------ 杂项状态 / query

    public static void glDrawBuffer(uint buf) => GL.glDrawBuffer(buf);
    public static void glDrawBuffers(int n, uint* bufs) { }
    public static void glReadBuffer(uint src) => GL.glReadBuffer(src);
    public static void glPolygonMode(uint face, uint mode) => GL.glPolygonMode(face, mode);
    public static void glPolygonOffset(float factor, float units) => GL.glPolygonOffset(factor, units);
    public static void glLogicOp(uint opcode) => GL.glLogicOp(opcode);
    public static void glTexBuffer(uint target, uint internalformat, uint buffer) => GL.glTexBuffer(target, internalformat, buffer);
    public static void glGenerateTextureMipmap(uint texture) => GL.glGenerateTextureMipmap(texture);

    public static void glGetTexLevelParameteriv(uint target, int level, uint pname, int* @params)
    {
        if (@params != null) GL.glGetTexLevelParameteriv(target, level, pname, new Span<int>(@params, 1));
    }

    public static void glGenQueries(int n, uint* ids) => GL.glGenQueries(n, new Span<uint>(ids, n));
    public static void glDeleteQueries(int n, uint* ids) => GL.glDeleteQueries(new ReadOnlySpan<uint>(ids, n));
    public static void glBeginQuery(uint target, uint id) => GL.glBeginQuery(target, id);
    public static void glEndQuery(uint target) => GL.glEndQuery(target);

    public static void glGetQueryObjectiv(uint id, uint pname, int* @params)
    {
        if (@params != null) GL.glGetQueryObjectiv(id, pname, new Span<int>(@params, 1));
    }

    public static void glGetQueryObjecti64v(uint id, uint pname, long* @params)
    {
        if (@params != null) GL.glGetQueryObjecti64v(id, pname, new Span<long>(@params, 1));
    }

    public static void glDrawElementsBaseVertex(uint mode, int count, uint type, void* indices, int basevertex)
        => GL.glDrawElementsBaseVertex(mode, count, type, (nint)indices, basevertex);

    public static void glDrawElementsInstancedBaseVertex(uint mode, int count, uint type, void* indices, int instancecount, int basevertex)
        => GL.glDrawElementsInstancedBaseVertex(mode, count, type, (nint)indices, instancecount, basevertex);
}
