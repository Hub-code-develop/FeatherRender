// SPDX-License-Identifier: MIT
using System.Text;

namespace FeatherRender;

// GL.State.cs  —— 常量 / 状态 / 缓冲·VAO·纹理·帧缓冲
// GL.Shader.cs —— 着色器 / 程序 / uniform / UBO 回填
// GL.Draw.cs   —— 绘制、清屏、像素读取
// GL.Modern.cs —— GL 4.5：DSA / UBO / sync / PBO / blit
// GL.Debug.cs  —— KHR_debug（本文件）

public static unsafe partial class GL
{
    public const uint GL_DEBUG_OUTPUT_SYNCHRONOUS = 0x8242;
    public const uint GL_DEBUG_NEXT_LOGGED_MESSAGE_LENGTH = 0x8243;
    public const uint GL_DEBUG_CALLBACK_FUNCTION = 0x8244, GL_DEBUG_CALLBACK_USER_PARAM = 0x8245;
    public const uint GL_DEBUG_SOURCE_API = 0x8246, GL_DEBUG_SOURCE_WINDOW_SYSTEM = 0x8247;
    public const uint GL_DEBUG_SOURCE_SHADER_COMPILER = 0x8248, GL_DEBUG_SOURCE_THIRD_PARTY = 0x8249;
    public const uint GL_DEBUG_SOURCE_APPLICATION = 0x824A, GL_DEBUG_SOURCE_OTHER = 0x824B;
    public const uint GL_DEBUG_TYPE_ERROR = 0x824C, GL_DEBUG_TYPE_DEPRECATED_BEHAVIOR = 0x824D;
    public const uint GL_DEBUG_TYPE_UNDEFINED_BEHAVIOR = 0x824E, GL_DEBUG_TYPE_PORTABILITY = 0x824F;
    public const uint GL_DEBUG_TYPE_PERFORMANCE = 0x8250, GL_DEBUG_TYPE_OTHER = 0x8251;
    public const uint GL_DEBUG_TYPE_MARKER = 0x8268, GL_DEBUG_TYPE_PUSH_GROUP = 0x8269, GL_DEBUG_TYPE_POP_GROUP = 0x826A;
    public const uint GL_DEBUG_SEVERITY_NOTIFICATION = 0x826B;
    public const uint GL_DEBUG_SEVERITY_HIGH = 0x9146, GL_DEBUG_SEVERITY_MEDIUM = 0x9147, GL_DEBUG_SEVERITY_LOW = 0x9148;
    public const uint GL_DEBUG_OUTPUT = 0x92E0;
    public const uint GL_DONT_CARE = 0x1100;

    public const uint GL_BUFFER = 0x82E0, GL_SHADER = 0x82E1, GL_PROGRAM = 0x82E2, GL_VERTEX_ARRAY = 0x82E3;
    public const uint GL_QUERY = 0x82E4, GL_PROGRAM_PIPELINE = 0x82E5, GL_SAMPLER = 0x82E6;
    public const uint GL_TEXTURE = 0x82E8;
    // 注意：对象标签用的 GL_RENDERBUFFER/GL_FRAMEBUFFER 值与 framebuffer target 同名但不同值，故改名避免冲突
    public const uint GL_LABEL_RENDERBUFFER = 0x82E9, GL_LABEL_FRAMEBUFFER = 0x82EA;

    /// <summary>GLDEBUGPROC：void(uint source, uint type, uint id, uint severity, int length, byte* message, void* userParam)。</summary>
    private static delegate* unmanaged[Cdecl]<uint, uint, uint, uint, int, byte*, void*, void> s_callback;
    private static void* s_userParam;
    private static bool s_debugOutput = true;

    private readonly struct ControlRule
    {
        public readonly uint Source, Type, Severity;
        public readonly byte Enabled;
        public ControlRule(uint source, uint type, uint severity, byte enabled)
        {
            Source = source; Type = type; Severity = severity; Enabled = enabled;
        }
    }

    private static readonly List<ControlRule> s_controls = new();
    private static readonly Stack<string> s_debugGroups = new();
    private static readonly Dictionary<(uint Kind, uint Name), string> s_objectLabels = new();
    private static readonly Dictionary<nint, string> s_ptrLabels = new();

    internal static void DebugReset()
    {
        s_callback = null;
        s_userParam = null;
        s_debugOutput = true;
        s_controls.Clear();
        s_debugGroups.Clear();
        s_objectLabels.Clear();
        s_ptrLabels.Clear();
    }

    // ---------------------------------------------------------------- 回调注册

    public static void glDebugMessageCallback(nint callback, void* userParam)
    {
        s_callback = (delegate* unmanaged[Cdecl]<uint, uint, uint, uint, int, byte*, void*, void>)callback;
        s_userParam = userParam;
    }

    public static void glDebugMessageCallbackARB(nint callback, void* userParam) => glDebugMessageCallback(callback, userParam);
    public static void glDebugMessageCallbackKHR(nint callback, void* userParam) => glDebugMessageCallback(callback, userParam);

    public static void glDebugMessageControl(uint source, uint type, uint severity, int count, ReadOnlySpan<uint> ids, byte enabled)
        => s_controls.Add(new ControlRule(source, type, severity, enabled));

    public static void glDebugMessageControlARB(uint source, uint type, uint severity, int count, ReadOnlySpan<uint> ids, byte enabled)
        => glDebugMessageControl(source, type, severity, count, ids, enabled);

    public static void glDebugMessageControlKHR(uint source, uint type, uint severity, int count, ReadOnlySpan<uint> ids, byte enabled)
        => glDebugMessageControl(source, type, severity, count, ids, enabled);

    public static void glDebugMessageInsert(uint source, uint type, uint id, uint severity, int length, string buf)
        => RaiseDebugMessage(source, type, severity, id, buf);

    public static void glDebugMessageInsertARB(uint source, uint type, uint id, uint severity, int length, string buf)
        => RaiseDebugMessage(source, type, severity, id, buf);

    public static void glDebugMessageInsertKHR(uint source, uint type, uint id, uint severity, int length, string buf)
        => RaiseDebugMessage(source, type, severity, id, buf);

    /// <summary>消息日志：本实现直接实时回调、不缓存，故永远返回 0 条。</summary>
    public static uint glGetDebugMessageLog(uint count, int bufSize,
        Span<uint> sources, Span<uint> types, Span<uint> ids, Span<uint> severities, Span<int> lengths, Span<byte> messageLog) => 0;

    public static uint glGetDebugMessageLogARB(uint count, int bufSize,
        Span<uint> sources, Span<uint> types, Span<uint> ids, Span<uint> severities, Span<int> lengths, Span<byte> messageLog) => 0;

    public static uint glGetDebugMessageLogKHR(uint count, int bufSize,
        Span<uint> sources, Span<uint> types, Span<uint> ids, Span<uint> severities, Span<int> lengths, Span<byte> messageLog) => 0;

    // ---------------------------------------------------------------- debug group

    public static void glPushDebugGroup(uint source, uint id, int length, string message)
    {
        s_debugGroups.Push(message);
        RaiseDebugMessage(source, GL_DEBUG_TYPE_PUSH_GROUP, GL_DEBUG_SEVERITY_NOTIFICATION, id, message);
    }

    public static void glPopDebugGroup()
    {
        string msg = s_debugGroups.Count > 0 ? s_debugGroups.Pop() : "";
        RaiseDebugMessage(GL_DEBUG_SOURCE_API, GL_DEBUG_TYPE_POP_GROUP, GL_DEBUG_SEVERITY_NOTIFICATION, 0, msg);
    }

    public static void glPushDebugGroupKHR(uint source, uint id, int length, string message) => glPushDebugGroup(source, id, length, message);
    public static void glPopDebugGroupKHR() => glPopDebugGroup();

    public static void glPushGroupMarkerEXT(int length, string message) => glPushDebugGroup(GL_DEBUG_SOURCE_API, 0, length, message);
    public static void glPopGroupMarkerEXT() => glPopDebugGroup();
    public static void glInsertEventMarkerEXT(int length, string message)
        => RaiseDebugMessage(GL_DEBUG_SOURCE_API, GL_DEBUG_TYPE_MARKER, GL_DEBUG_SEVERITY_NOTIFICATION, 0, message);

    // ---------------------------------------------------------------- 对象标签

    public static void glObjectLabel(uint identifier, uint name, int length, string label)
        => s_objectLabels[(identifier, name)] = label;

    public static void glObjectLabelKHR(uint identifier, uint name, int length, string label) => glObjectLabel(identifier, name, length, label);

    public static void glGetObjectLabel(uint identifier, uint name, int bufSize, Span<int> length, Span<byte> label)
    {
        string s = s_objectLabels.GetValueOrDefault((identifier, name), "");
        WriteLabel(s, bufSize, length, label);
    }

    public static void glGetObjectLabelKHR(uint identifier, uint name, int bufSize, Span<int> length, Span<byte> label)
        => glGetObjectLabel(identifier, name, bufSize, length, label);

    public static void glLabelObjectEXT(uint type, uint obj, int length, string label) => glObjectLabel(type, obj, length, label);
    public static void glGetObjectLabelEXT(uint type, uint obj, int bufSize, Span<int> length, Span<byte> label)
        => glGetObjectLabel(type, obj, bufSize, length, label);

    public static void glObjectPtrLabel(nint ptr, int length, string label) => s_ptrLabels[ptr] = label;
    public static void glObjectPtrLabelKHR(nint ptr, int length, string label) => glObjectPtrLabel(ptr, length, label);

    public static void glGetObjectPtrLabel(nint ptr, int bufSize, Span<int> length, Span<byte> label)
        => WriteLabel(s_ptrLabels.GetValueOrDefault(ptr, ""), bufSize, length, label);

    public static void glGetObjectPtrLabelKHR(nint ptr, int bufSize, Span<int> length, Span<byte> label)
        => glGetObjectPtrLabel(ptr, bufSize, length, label);

    private static void WriteLabel(string s, int bufSize, Span<int> length, Span<byte> label)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(s + "\0");
        if (length.Length > 0) length[0] = bytes.Length - 1;
        int n = Math.Min(bytes.Length, Math.Max(0, bufSize));
        if (label.Length > 0) bytes.AsSpan(0, n).CopyTo(label);
    }

    public static void glGetPointerv(uint pname, Span<nint> @params)
    {
        if (@params.Length > 0) @params[0] = (nint)s_callback;
    }

    public static void glGetPointervKHR(uint pname, Span<nint> @params) => glGetPointerv(pname, @params);

    // ---------------------------------------------------------------- 内部：派发

    private static bool EnabledByControl(uint source, uint type, uint severity)
    {
        byte enabled = 1;
        foreach (var r in s_controls)
        {
            if (r.Source != GL_DONT_CARE && r.Source != source) continue;
            if (r.Type != GL_DONT_CARE && r.Type != type) continue;
            if (r.Severity != GL_DONT_CARE && r.Severity != severity) continue;
            enabled = r.Enabled; // 后注册的覆盖先注册的
        }
        return enabled != 0;
    }

    internal static void RaiseDebugMessage(uint source, uint type, uint severity, uint id, string message)
    {
        if (!s_debugOutput || s_callback == null || !EnabledByControl(source, type, severity)) return;
        byte[] bytes = Encoding.UTF8.GetBytes(message + "\0");
        fixed (byte* p = bytes)
        {
            s_callback(source, type, id, severity, bytes.Length - 1, p, s_userParam);
        }
    }
}
