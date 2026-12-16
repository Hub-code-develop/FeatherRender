// SPDX-License-Identifier: MIT
using System.Runtime.InteropServices;
using FeatherRender.Glsl;

namespace FeatherRender;

// ---------------------------------------------------------------------------------------------
//  GL：纯 C# 的 OpenGL 实现（软件光栅化，不依赖任何原生库）。
//  函数名与常量沿用 OpenGL 官方命名，便于对照规范与既有 GL 代码。
//  GL.State.cs   —— 常量、上下文状态、缓冲 / VAO / 纹理 / 帧缓冲
//  GL.Shader.cs  —— 着色器 / 程序 / uniform
//  GL.Draw.cs    —— 绘制、清屏、像素读取
//  Rasterizer.cs —— 光栅化与逐片元处理
// ---------------------------------------------------------------------------------------------

public static partial class GL
{
    // ---------------------------------------------------------------- 常量（与 glcorearb.h 一致）

    public const uint GL_POINTS = 0x0000;
    public const uint GL_LINES = 0x0001;
    public const uint GL_TRIANGLES = 0x0004;
    public const uint GL_TRIANGLE_STRIP = 0x0005;
    public const uint GL_TRIANGLE_FAN = 0x0006;

    public const uint GL_DEPTH_BUFFER_BIT = 0x0100;
    public const uint GL_STENCIL_BUFFER_BIT = 0x0400;
    public const uint GL_COLOR_BUFFER_BIT = 0x4000;

    public const uint GL_FALSE = 0;
    public const uint GL_TRUE = 1;

    public const uint GL_POINTS_BIT = 0x0000;
    public const uint GL_NEVER = 0x0200;
    public const uint GL_LESS = 0x0201;
    public const uint GL_EQUAL = 0x0202;
    public const uint GL_LEQUAL = 0x0203;
    public const uint GL_GREATER = 0x0204;
    public const uint GL_NOTEQUAL = 0x0205;
    public const uint GL_GEQUAL = 0x0206;
    public const uint GL_ALWAYS = 0x0207;

    public const uint GL_FRONT = 0x0404;
    public const uint GL_BACK = 0x0405;
    public const uint GL_FRONT_AND_BACK = 0x0408;
    public const uint GL_CW = 0x0900;
    public const uint GL_CCW = 0x0901;

    public const uint GL_ZERO = 0;
    public const uint GL_ONE = 1;
    public const uint GL_SRC_COLOR = 0x0300;
    public const uint GL_ONE_MINUS_SRC_COLOR = 0x0301;
    public const uint GL_SRC_ALPHA = 0x0302;
    public const uint GL_ONE_MINUS_SRC_ALPHA = 0x0303;
    public const uint GL_DST_ALPHA = 0x0304;
    public const uint GL_ONE_MINUS_DST_ALPHA = 0x0305;
    public const uint GL_DST_COLOR = 0x0306;
    public const uint GL_ONE_MINUS_DST_COLOR = 0x0307;
    public const uint GL_SRC_ALPHA_SATURATE = 0x0308;

    public const uint GL_FUNC_ADD = 0x8006;
    public const uint GL_FUNC_SUBTRACT = 0x800A;
    public const uint GL_FUNC_REVERSE_SUBTRACT = 0x800B;

    public const uint GL_DEPTH_TEST = 0x0B71;
    public const uint GL_CULL_FACE = 0x0B44;
    public const uint GL_BLEND = 0x0BE2;
    public const uint GL_SCISSOR_TEST = 0x0C11;

    public const uint GL_ARRAY_BUFFER = 0x8892;
    public const uint GL_ELEMENT_ARRAY_BUFFER = 0x8893;
    public const uint GL_STREAM_DRAW = 0x88E0;
    public const uint GL_STATIC_DRAW = 0x88E4;
    public const uint GL_DYNAMIC_DRAW = 0x88E8;

    public const uint GL_BYTE = 0x1400;
    public const uint GL_UNSIGNED_BYTE = 0x1401;
    public const uint GL_SHORT = 0x1402;
    public const uint GL_UNSIGNED_SHORT = 0x1403;
    public const uint GL_INT = 0x1404;
    public const uint GL_UNSIGNED_INT = 0x1405;
    public const uint GL_FLOAT = 0x1406;

    public const uint GL_FRAGMENT_SHADER = 0x8B30;
    public const uint GL_VERTEX_SHADER = 0x8B31;
    public const uint GL_COMPILE_STATUS = 0x8B81;
    public const uint GL_LINK_STATUS = 0x8B82;
    public const uint GL_INFO_LOG_LENGTH = 0x8B84;
    public const uint GL_ACTIVE_UNIFORMS = 0x8B86;
    public const uint GL_SHADER_TYPE = 0x8B4F;
    public const uint GL_CURRENT_PROGRAM = 0x8B8D;

    public const uint GL_TEXTURE_2D = 0x0DE1;
    public const uint GL_TEXTURE0 = 0x84C0;
    public const uint GL_TEXTURE_MIN_FILTER = 0x2801;
    public const uint GL_TEXTURE_MAG_FILTER = 0x2800;
    public const uint GL_TEXTURE_WRAP_S = 0x2802;
    public const uint GL_TEXTURE_WRAP_T = 0x2803;
    public const uint GL_NEAREST = 0x2600;
    public const uint GL_LINEAR = 0x2601;
    public const uint GL_REPEAT = 0x2901;
    public const uint GL_CLAMP_TO_EDGE = 0x812F;

    public const uint GL_RED = 0x1903;
    public const uint GL_RGB = 0x1907;
    public const uint GL_RGBA = 0x1908;
    public const uint GL_R8 = 0x8229;
    public const uint GL_RGBA8 = 0x8058;
    public const uint GL_DEPTH_COMPONENT = 0x1902;
    public const uint GL_DEPTH_COMPONENT16 = 0x81A5;
    public const uint GL_DEPTH_COMPONENT24 = 0x81A6;

    public const uint GL_FRAMEBUFFER = 0x8D40;
    public const uint GL_READ_FRAMEBUFFER = 0x8CA8;
    public const uint GL_DRAW_FRAMEBUFFER = 0x8CA9;
    public const uint GL_RENDERBUFFER = 0x8D41;
    public const uint GL_COLOR_ATTACHMENT0 = 0x8CE0;
    public const uint GL_DEPTH_ATTACHMENT = 0x8D00;
    public const uint GL_FRAMEBUFFER_COMPLETE = 0x8CD5;
    public const uint GL_FRAMEBUFFER_INCOMPLETE_ATTACHMENT = 0x8CD6;
    public const uint GL_FRAMEBUFFER_INCOMPLETE_MISSING_ATTACHMENT = 0x8CD7;
    public const uint GL_FRAMEBUFFER_UNSUPPORTED = 0x8CDD;

    public const uint GL_VIEWPORT = 0x0BA2;
    public const uint GL_ARRAY_BUFFER_BINDING = 0x8894;
    public const uint GL_ELEMENT_ARRAY_BUFFER_BINDING = 0x8895;
    public const uint GL_VERTEX_ARRAY_BINDING = 0x85B5;
    public const uint GL_DRAW_FRAMEBUFFER_BINDING = 0x8CA6;
    public const uint GL_READ_FRAMEBUFFER_BINDING = 0x8CAA;
    public const uint GL_RENDERBUFFER_BINDING = 0x8CA7;
    public const uint GL_MAX_TEXTURE_SIZE = 0x0D33;
    public const uint GL_MAX_VERTEX_ATTRIBS = 0x8869;
    public const uint GL_MAX_TEXTURE_IMAGE_UNITS = 0x8872;
    public const uint GL_MAJOR_VERSION = 0x821B;
    public const uint GL_MINOR_VERSION = 0x821C;
    public const uint GL_DEPTH_CLEAR_VALUE = 0x0B73;
    public const uint GL_COLOR_CLEAR_VALUE = 0x0C22;

    public const uint GL_NO_ERROR = 0;
    public const uint GL_INVALID_ENUM = 0x0500;
    public const uint GL_INVALID_VALUE = 0x0501;
    public const uint GL_INVALID_OPERATION = 0x0502;
    public const uint GL_OUT_OF_MEMORY = 0x0505;
    public const uint GL_INVALID_FRAMEBUFFER_OPERATION = 0x0506;

    // ---- GL 4.x：buffer storage / mapping / DSA / UBO / sync / query
    public const uint GL_UNIFORM_BUFFER = 0x8A11;
    public const uint GL_PIXEL_PACK_BUFFER = 0x88EB, GL_PIXEL_UNPACK_BUFFER = 0x88EC;
    public const uint GL_COPY_READ_BUFFER = 0x8F36, GL_COPY_WRITE_BUFFER = 0x8F37;
    public const uint GL_TRANSFORM_FEEDBACK_BUFFER = 0x8C8E;
    public const uint GL_MAP_READ_BIT = 0x0001, GL_MAP_WRITE_BIT = 0x0002;
    public const uint GL_MAP_INVALIDATE_RANGE_BIT = 0x0004, GL_MAP_INVALIDATE_BUFFER_BIT = 0x0008;
    public const uint GL_MAP_FLUSH_EXPLICIT_BIT = 0x0010, GL_MAP_UNSYNCHRONIZED_BIT = 0x0020;
    public const uint GL_DYNAMIC_STORAGE_BIT = 0x0100, GL_CLIENT_STORAGE_BIT = 0x0200;
    public const uint GL_SYNC_GPU_COMMANDS_COMPLETE = 0x9117;
    public const uint GL_ALREADY_SIGNALED = 0x911A, GL_TIMEOUT_EXPIRED = 0x911B;
    public const uint GL_CONDITION_SATISFIED = 0x911C, GL_WAIT_FAILED = 0x911D;
    public const uint GL_SYNC_FLUSH_COMMANDS_BIT = 0x00000001;
    public const ulong GL_TIMEOUT_IGNORED = 0xFFFFFFFFFFFFFFFF;
    public const uint GL_COLOR = 0x1800, GL_DEPTH = 0x1801, GL_STENCIL = 0x1802;
    public const uint GL_MAX_UNIFORM_BUFFER_BINDINGS = 0x8A2F, GL_MAX_UNIFORM_BLOCK_SIZE = 0x8A30;
    public const uint GL_UNIFORM_BLOCK_DATA_SIZE = 0x8A40, GL_UNIFORM_BLOCK_ACTIVE_UNIFORMS = 0x8A42;
    public const uint GL_UNIFORM_BLOCK_BINDING = 0x8A3F;
    public const uint GL_UNIFORM_OFFSET = 0x8A3C, GL_UNIFORM_SIZE = 0x8A3D, GL_UNIFORM_TYPE = 0x8A37;
    public const uint GL_ACTIVE_UNIFORM_BLOCKS = 0x8A36;
    public const uint GL_UNIFORM_BUFFER_BINDING = 0x8A28, GL_UNIFORM_BUFFER_START = 0x8A29, GL_UNIFORM_BUFFER_SIZE = 0x8A2A;
    public const uint GL_QUERY_RESULT = 0x8866, GL_QUERY_RESULT_AVAILABLE = 0x8867;
    public const uint GL_SAMPLES_PASSED = 0x8914, GL_ANY_SAMPLES_PASSED = 0x8C2F;
    public const uint GL_TEXTURE_2D_ARRAY = 0x8C1A, GL_TEXTURE_3D = 0x806F;

    public const int MaxAttribs = 32;
    public const int MaxTextureUnits = 16;
    public const int MaxVertexBufferBindings = 16;
    public const int MaxUniformBufferBindings = 72;

    // ---------------------------------------------------------------- 内部对象模型

    internal sealed class BufferObject
    {
        public byte[] Data = [];
        public uint Target; // 最近一次绑定的目标（仅用于诊断）
        public int Size => Data.Length;
        internal GCHandle Pin;      // glMapBufferRange 期间固定数组，供 native 直接读写
        internal bool Mapped;
        internal bool Immutable;    // glBufferStorage：存储不可变，glBufferData 会被拒绝
    }

    internal struct AttribInfo
    {
        public bool Enabled;
        public bool Integer;
        public int Size;
        public uint Type;
        public bool Normalized;
        public int Stride;
        public nint Offset;
        public uint Buffer;
        public int Binding;          // glVertexAttribBinding 指定的 buffer binding index
        public bool UsesBinding;     // glVertexAttribFormat 系列：buffer/stride/offset 取自 binding
    }

    /// <summary>glBindVertexBuffer 定义的顶点缓冲绑定点。</summary>
    internal struct BindingInfo
    {
        public uint Buffer;
        public nint Offset;
        public int Stride;
    }

    internal sealed class VertexArrayObject
    {
        public readonly AttribInfo[] Attribs = new AttribInfo[MaxAttribs];
        public readonly int[] Divisors = new int[MaxAttribs];
        public readonly BindingInfo[] Bindings = new BindingInfo[MaxVertexBufferBindings];
        public uint ElementBuffer;
        public bool HasElementBuffer;
    }

    /// <summary>软件光栅化是同步的，fence 一创建即视为已 signaled。</summary>
    internal sealed class SyncObject
    {
        public bool Signaled = true;
    }

    internal sealed class ShaderObject
    {
        public uint Type;
        public string Source = "";
        public bool Compiled;
        public string InfoLog = "";
        public CompiledShader? Unit;
    }

    internal sealed class ProgramObject
    {
        public readonly List<uint> Attached = new();
        public readonly Dictionary<string, uint> AttribBindings = new();
        public bool Linked;
        public string InfoLog = "";
        public LinkedProgramData? Data;
    }

    internal sealed class LinkedProgramData
    {
        public CompiledShader Vertex = null!, Fragment = null!;
        public string[] UniformNames = [];
        public VType[] UniformTypes = [];
        public int[] VertexUniformMap = [];   // 链接后位置 → 顶点着色器局部索引（-1 表示不在此阶段）
        public int[] FragmentUniformMap = [];
        public Value[] VertexUniformValues = [];
        public Value[] FragmentUniformValues = [];
        public int[] AttribSlotMap = [];        // VAO 属性 location → 顶点着色器输入下标（-1 表示该 location 未使用）
        public int[] FragmentInputMap = [];     // 片元第 j 个 in ← 顶点第几个 out（-1 未匹配）
        public int VertexOutputCount;
        public readonly Dictionary<string, int> UniformLocations = new();
        // ---- UBO：std140 布局查询与绑定
        public UniformBlockData[] Blocks = [];
        public readonly Dictionary<string, int> BlockIndexByName = new();
        public readonly Dictionary<string, UniformBlockUniformInfo> UniformBlockLayout = new();

        public int GetUniformLocation(string name) => UniformLocations.TryGetValue(name, out int loc) ? loc : -1;
    }

    internal sealed class UniformBlockData
    {
        public string Name = "";
        public int Size;
        public int BindingPoint;
        public int[] UniformIndices = [];  // 扁平 uniform location
        public int[] Offsets = [];         // std140 字节偏移
        public int[] Sizes = [];
    }

    internal readonly struct UniformBlockUniformInfo
    {
        public readonly int OffsetIndex;   // 扁平 uniform location
        public readonly int Offset;        // std140 字节偏移
        public readonly int Size;
        public UniformBlockUniformInfo(int offsetIndex, int offset, int size)
        {
            OffsetIndex = offsetIndex; Offset = offset; Size = size;
        }
    }

    internal sealed class TextureObject
    {
        public int Width;
        public int Height;
        public uint InternalFormat = GL_RGBA8;
        public byte[] Pixels = []; // 一律 RGBA8 存储，4 字节/像素；RGBA 格式上传时可零拷贝复用
        public uint MagFilter = GL_NEAREST;
        public uint MinFilter = GL_NEAREST;
        public uint WrapS = GL_CLAMP_TO_EDGE;
        public uint WrapT = GL_CLAMP_TO_EDGE;
        public bool Allocated => Pixels.Length > 0;

        public int Wrap(float u, int size, uint mode)
        {
            int i = (int)MathF.Floor(u * size);
            if (mode == GL_REPEAT) { i %= size; if (i < 0) i += size; }
            else i = Math.Clamp(i, 0, size - 1);
            return i;
        }

        public Value Sample(float u, float v)
        {
            if (!Allocated || Width <= 0 || Height <= 0) return Value.Vec4(0f, 0f, 0f, 1f);
            int x = Wrap(u, Width, WrapS), y = Wrap(v, Height, WrapT);
            return Texel(x, y);
        }

        /// <summary>texelFetch：按整数像素坐标取纹素，不做过滤与环绕（越界钳制）。</summary>
        public Value Fetch(int x, int y)
        {
            if (!Allocated || Width <= 0 || Height <= 0) return Value.Vec4(0f, 0f, 0f, 1f);
            return Texel(Math.Clamp(x, 0, Width - 1), Math.Clamp(y, 0, Height - 1));
        }

        private Value Texel(int x, int y)
        {
            int idx = (y * Width + x) * 4;
            const float k = 1f / 255f;
            return Value.Vec4(Pixels[idx] * k, Pixels[idx + 1] * k, Pixels[idx + 2] * k, Pixels[idx + 3] * k);
        }
    }

    internal sealed class RenderbufferObject
    {
        public int Width;
        public int Height;
        public uint InternalFormat;
        public byte[]? Color;
        public float[]? Depth;
        public bool Allocated => Color is not null || Depth is not null;
    }

    internal sealed class FramebufferObject
    {
        // id 0（默认帧缓冲）直接用 Color / Depth；其余用附件对象
        public int Width;
        public int Height;
        public byte[]? Color;
        public float[]? Depth;
        public TextureObject? ColorTexture;
        public RenderbufferObject? ColorRenderbuffer;
        public RenderbufferObject? DepthRenderbuffer;
        public TextureObject? DepthTexture;
    }

    // ---------------------------------------------------------------- 上下文状态

    private static bool s_initialized;

    internal static readonly Dictionary<uint, BufferObject> s_buffers = new();
    internal static readonly Dictionary<uint, VertexArrayObject> s_vaos = new();
    internal static readonly Dictionary<uint, ShaderObject> s_shaders = new();
    internal static readonly Dictionary<uint, ProgramObject> s_programs = new();
    internal static readonly Dictionary<uint, TextureObject> s_textures = new();
    internal static readonly Dictionary<uint, RenderbufferObject> s_renderbuffers = new();
    internal static readonly Dictionary<uint, FramebufferObject> s_framebuffers = new();

    private static uint s_nextBuffer = 1, s_nextVao = 1, s_nextShader = 1, s_nextProgram = 1;
    private static uint s_nextTexture = 1, s_nextRenderbuffer = 1, s_nextFramebuffer = 1;

    internal static FramebufferObject s_defaultFramebuffer = new();
    private static VertexArrayObject s_defaultVao = new();

    private static uint s_boundArrayBuffer;
    private static uint s_boundPixelPackBuffer, s_boundPixelUnpackBuffer, s_boundUniformBuffer;
    internal static readonly uint[] s_uniformBufferBindings = new uint[MaxUniformBufferBindings];
    internal static readonly Dictionary<uint, SyncObject> s_syncObjects = new();
    private static uint s_nextSync = 1;
    private static uint s_boundVertexArray;
    private static uint s_boundProgram;
    private static uint s_drawFramebuffer;
    private static uint s_readFramebuffer;
    private static uint s_boundRenderbuffer;
    private static int s_activeTextureUnit;
    internal static readonly uint[] s_boundTextures = new uint[MaxTextureUnits];
    internal static readonly TextureObject[] s_textureUnits = new TextureObject[MaxTextureUnits];

    internal static int[] s_viewport = [0, 0, 0, 0];
    internal static int[] s_scissor = [0, 0, 0, 0];
    internal static bool s_scissorTest;

    internal static readonly bool[] s_caps = new bool[3]; // 0 depth / 1 cull / 2 blend
    private const int CapDepth = 0, CapCull = 1, CapBlend = 2;

    internal static float[] s_clearColor = [0f, 0f, 0f, 0f];
    internal static double s_clearDepth = 1.0;
    internal static int s_clearStencil = 0;

    internal static uint s_depthFunc = GL_LESS;
    internal static bool s_depthMask = true;
    internal static bool[] s_colorMask = [true, true, true, true];
    internal static uint s_cullFace = GL_BACK;
    internal static uint s_frontFace = GL_CCW;
    internal static uint s_blendSrcRgb = GL_ONE, s_blendDstRgb = GL_ZERO;
    internal static uint s_blendSrcAlpha = GL_ONE, s_blendDstAlpha = GL_ZERO;
    internal static uint s_blendEquation = GL_FUNC_ADD;
    internal static float s_depthNear = 0f, s_depthFar = 1f;

    private static uint s_error;

    internal static ExecContext s_exec = new();

    // ---------------------------------------------------------------- 初始化 / 错误

    /// <summary>
    /// 初始化一个无窗口的软件 GL 上下文：默认帧缓冲宽 <paramref name="width"/>、高 <paramref name="height"/>，
    /// 带 RGBA8 颜色与 24 位深度。之后即可直接调用 <c>gl*</c> 函数渲染，用 <see cref="glReadPixels"/> 取回像素。
    /// </summary>
    public static void Initialize(int width = 256, int height = 256)
    {
        if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width), "帧缓冲尺寸必须为正");
        foreach (var b in s_buffers.Values) if (b.Pin.IsAllocated) b.Pin.Free();
        s_buffers.Clear(); s_vaos.Clear(); s_shaders.Clear(); s_programs.Clear();
        s_textures.Clear(); s_renderbuffers.Clear(); s_framebuffers.Clear();
        s_syncObjects.Clear(); s_nextSync = 1;
        Array.Clear(s_uniformBufferBindings);
        s_nextBuffer = s_nextVao = s_nextShader = s_nextProgram = 1;
        s_nextTexture = s_nextRenderbuffer = s_nextFramebuffer = 1;

        s_defaultFramebuffer = new FramebufferObject
        {
            Width = width,
            Height = height,
            Color = new byte[width * height * 4],
            Depth = new float[width * height],
        };
        s_defaultVao = new VertexArrayObject();

        s_boundArrayBuffer = 1; s_boundVertexArray = 0; s_boundProgram = 0;
        s_boundPixelPackBuffer = s_boundPixelUnpackBuffer = s_boundUniformBuffer = 0;
        s_drawFramebuffer = 0; s_readFramebuffer = 0; s_boundRenderbuffer = 0;
        s_activeTextureUnit = 0;
        Array.Clear(s_boundTextures); Array.Clear(s_textureUnits);
        s_viewport = [0, 0, width, height];
        s_scissor = [0, 0, width, height];
        s_scissorTest = false;
        Array.Clear(s_caps);
        s_clearColor = [0f, 0f, 0f, 0f];
        s_clearDepth = 1.0; s_clearStencil = 0;
        s_depthFunc = GL_LESS; s_depthMask = true;
        s_colorMask = [true, true, true, true];
        s_cullFace = GL_BACK; s_frontFace = GL_CCW;
        s_blendSrcRgb = GL_ONE; s_blendDstRgb = GL_ZERO;
        s_blendSrcAlpha = GL_ONE; s_blendDstAlpha = GL_ZERO;
        s_blendEquation = GL_FUNC_ADD;
        s_depthNear = 0f; s_depthFar = 1f;
        s_error = GL_NO_ERROR;
        s_exec = new ExecContext();
        DebugReset();
        s_initialized = true;
    }

    private static void EnsureInitialized()
    {
        if (!s_initialized) Initialize();
    }

    internal static bool ScissorEnabled() => s_scissorTest;
    internal static (int X, int Y, int W, int H) ScissorRect() => (s_scissor[0], s_scissor[1], s_scissor[2], s_scissor[3]);

    internal static void SetError(uint error)
    {
        if (error != GL_NO_ERROR)
            RaiseDebugMessage(GL_DEBUG_SOURCE_API, GL_DEBUG_TYPE_ERROR, GL_DEBUG_SEVERITY_MEDIUM,
                error, $"GL error 0x{error:X4}");
        if (s_error == GL_NO_ERROR) s_error = error;
    }

    public static uint glGetError()
    {
        uint e = s_error;
        s_error = GL_NO_ERROR;
        return e;
    }

    // ---------------------------------------------------------------- 状态开关

    private static int CapIndex(uint cap) => cap switch
    {
        GL_DEPTH_TEST => CapDepth,
        GL_CULL_FACE => CapCull,
        GL_BLEND => CapBlend,
        _ => -1,
    };

    public static void glEnable(uint cap)
    {
        EnsureInitialized();
        int i = CapIndex(cap);
        if (i < 0) { SetError(GL_INVALID_ENUM); return; }
        s_caps[i] = true;
    }

    public static void glDisable(uint cap)
    {
        EnsureInitialized();
        int i = CapIndex(cap);
        if (i < 0) { SetError(GL_INVALID_ENUM); return; }
        s_caps[i] = false;
    }

    public static bool glIsEnabled(uint cap)
    {
        int i = CapIndex(cap);
        return i >= 0 && s_caps[i];
    }

    public static void glViewport(int x, int y, int width, int height)
    {
        if (width < 0 || height < 0) { SetError(GL_INVALID_VALUE); return; }
        s_viewport = [x, y, width, height];
    }

    public static void glScissor(int x, int y, int width, int height)
    {
        if (width < 0 || height < 0) { SetError(GL_INVALID_VALUE); return; }
        s_scissor = [x, y, width, height];
    }

    public static void glClearColor(float r, float g, float b, float a) => s_clearColor = [r, g, b, a];
    public static void glClearDepth(double depth) => s_clearDepth = Math.Clamp(depth, 0.0, 1.0);
    public static void glClearStencil(int s) => s_clearStencil = s;

    public static void glColorMask(bool r, bool g, bool b, bool a) => s_colorMask = [r, g, b, a];
    public static void glDepthMask(bool flag) => s_depthMask = flag;

    public static void glDepthFunc(uint func)
    {
        if (func < GL_NEVER || func > GL_ALWAYS) { SetError(GL_INVALID_ENUM); return; }
        s_depthFunc = func;
    }

    public static void glDepthRange(double n, double f)
    {
        s_depthNear = (float)Math.Clamp(n, 0.0, 1.0);
        s_depthFar = (float)Math.Clamp(f, 0.0, 1.0);
    }

    public static void glCullFace(uint mode)
    {
        if (mode is not (GL_FRONT or GL_BACK or GL_FRONT_AND_BACK)) { SetError(GL_INVALID_ENUM); return; }
        s_cullFace = mode;
    }

    public static void glFrontFace(uint mode)
    {
        if (mode is not (GL_CW or GL_CCW)) { SetError(GL_INVALID_ENUM); return; }
        s_frontFace = mode;
    }

    public static void glBlendFunc(uint sfactor, uint dfactor) => glBlendFuncSeparate(sfactor, dfactor, sfactor, dfactor);

    public static void glBlendFuncSeparate(uint sfactorRGB, uint dfactorRGB, uint sfactorAlpha, uint dfactorAlpha)
    {
        if (!ValidBlendFactor(sfactorRGB) || !ValidBlendFactor(dfactorRGB) || !ValidBlendFactor(sfactorAlpha) || !ValidBlendFactor(dfactorAlpha))
        { SetError(GL_INVALID_ENUM); return; }
        s_blendSrcRgb = sfactorRGB; s_blendDstRgb = dfactorRGB;
        s_blendSrcAlpha = sfactorAlpha; s_blendDstAlpha = dfactorAlpha;
    }

    private static bool ValidBlendFactor(uint f) => f is GL_ZERO or GL_ONE or GL_SRC_COLOR or GL_ONE_MINUS_SRC_COLOR
        or GL_SRC_ALPHA or GL_ONE_MINUS_SRC_ALPHA or GL_DST_ALPHA or GL_ONE_MINUS_DST_ALPHA
        or GL_DST_COLOR or GL_ONE_MINUS_DST_COLOR or GL_SRC_ALPHA_SATURATE;

    public static void glBlendEquation(uint mode)
    {
        if (mode is not (GL_FUNC_ADD or GL_FUNC_SUBTRACT or GL_FUNC_REVERSE_SUBTRACT)) { SetError(GL_INVALID_ENUM); return; }
        s_blendEquation = mode;
    }

    public static void glFinish() { }
    public static void glFlush() { }

    // ---------------------------------------------------------------- glGetIntegerv（常用项）

    public static int glGetIntegerv(uint pname)
    {
        EnsureInitialized();
        switch (pname)
        {
            case GL_VIEWPORT: return s_viewport[2]; // 标量返回宽度？见下方 4 分量重载
            case GL_ARRAY_BUFFER_BINDING: return (int)s_boundArrayBuffer;
            case GL_ELEMENT_ARRAY_BUFFER_BINDING: return (int)CurrentVao.ElementBuffer;
            case GL_VERTEX_ARRAY_BINDING: return (int)s_boundVertexArray;
            case GL_CURRENT_PROGRAM: return (int)s_boundProgram;
            case GL_DRAW_FRAMEBUFFER_BINDING: return (int)s_drawFramebuffer;
            case GL_READ_FRAMEBUFFER_BINDING: return (int)s_readFramebuffer;
            case GL_RENDERBUFFER_BINDING: return (int)s_boundRenderbuffer;
            case GL_MAX_TEXTURE_SIZE: return 16384;
            case GL_MAX_VERTEX_ATTRIBS: return MaxAttribs;
            case GL_MAX_TEXTURE_IMAGE_UNITS: return MaxTextureUnits;
            case GL_MAJOR_VERSION: return Persona.Major;
            case GL_MINOR_VERSION: return Persona.Minor;
            case GL_NUM_EXTENSIONS: return Persona.Extensions.Length;
            case GL_CONTEXT_PROFILE_MASK: return (int)(Persona.CoreProfile ? GL_CONTEXT_CORE_PROFILE_BIT : GL_CONTEXT_COMPATIBILITY_PROFILE_BIT);
            case GL_DEPTH_CLEAR_VALUE: return (int)s_clearDepth;
            default: SetError(GL_INVALID_ENUM); return 0;
        }
    }

    /// <summary>四分量查询（GL_VIEWPORT / GL_SCISSOR_BOX / GL_COLOR_CLEAR_VALUE ...）。</summary>
    public static void glGetIntegerv(uint pname, Span<int> data)
    {
        switch (pname)
        {
            case GL_VIEWPORT:
                for (int i = 0; i < 4 && i < data.Length; i++) data[i] = s_viewport[i];
                return;
            case GL_COLOR_CLEAR_VALUE:
                for (int i = 0; i < 4 && i < data.Length; i++) data[i] = (int)(s_clearColor[i] * int.MaxValue);
                return;
            default:
                if (data.Length > 0) data[0] = glGetIntegerv(pname);
                return;
        }
    }

    public static void glGetFloatv(uint pname, Span<float> data)
    {
        switch (pname)
        {
            case GL_COLOR_CLEAR_VALUE:
                for (int i = 0; i < 4 && i < data.Length; i++) data[i] = s_clearColor[i];
                return;
            case GL_DEPTH_CLEAR_VALUE:
                if (data.Length > 0) data[0] = (float)s_clearDepth;
                return;
            default:
                SetError(GL_INVALID_ENUM);
                return;
        }
    }

    public static void glPixelStorei(uint pname, int param) { }

    // ---------------------------------------------------------------- 缓冲对象

    public static void glGenBuffers(int n, Span<uint> buffers)
    {
        for (int i = 0; i < n; i++)
        {
            uint id = s_nextBuffer++;
            s_buffers[id] = new BufferObject();
            buffers[i] = id;
        }
    }

    public static void glDeleteBuffers(ReadOnlySpan<uint> buffers)
    {
        foreach (uint id in buffers)
        {
            if (s_buffers.TryGetValue(id, out var old) && old.Pin.IsAllocated) old.Pin.Free();
            s_buffers.Remove(id);
            if (s_boundArrayBuffer == id) s_boundArrayBuffer = 0;
            if (s_boundPixelPackBuffer == id) s_boundPixelPackBuffer = 0;
            if (s_boundPixelUnpackBuffer == id) s_boundPixelUnpackBuffer = 0;
            if (s_boundUniformBuffer == id) s_boundUniformBuffer = 0;
            for (int i = 0; i < s_uniformBufferBindings.Length; i++)
                if (s_uniformBufferBindings[i] == id) s_uniformBufferBindings[i] = 0;
            if (CurrentVao.ElementBuffer == id) CurrentVao.ElementBuffer = 0;
        }
    }

    public static void glBindBuffer(uint target, uint buffer)
    {
        EnsureInitialized();
        if (buffer != 0 && !s_buffers.ContainsKey(buffer)) { SetError(GL_INVALID_OPERATION); return; }
        switch (target)
        {
            case GL_ARRAY_BUFFER:
                s_boundArrayBuffer = buffer;
                break;
            case GL_ELEMENT_ARRAY_BUFFER:
                CurrentVao.ElementBuffer = buffer;
                break;
            case GL_PIXEL_PACK_BUFFER: s_boundPixelPackBuffer = buffer; break;
            case GL_PIXEL_UNPACK_BUFFER: s_boundPixelUnpackBuffer = buffer; break;
            case GL_UNIFORM_BUFFER: s_boundUniformBuffer = buffer; break;
            case GL_COPY_READ_BUFFER:
            case GL_COPY_WRITE_BUFFER:
                // 与 ARRAY_BUFFER 共享绑定点：软件实现里拷贝直接按 id 取对象，这里只记录。
                break;
            default:
                SetError(GL_INVALID_ENUM);
                break;
        }
    }

    public static void glBufferData(uint target, nint size, ReadOnlySpan<byte> data, uint usage)
    {
        var buf = BoundBuffer(target);
        if (buf is null) { SetError(GL_INVALID_OPERATION); return; }
        if (size < 0 || data.Length > size) { SetError(GL_INVALID_VALUE); return; }
        buf.Data = new byte[size];
        data.CopyTo(buf.Data);
    }

    public static void glBufferData(uint target, nint size, uint usage) => glBufferData(target, size, ReadOnlySpan<byte>.Empty, usage);

    public static void glBufferSubData(uint target, nint offset, nint size, ReadOnlySpan<byte> data)
    {
        var buf = BoundBuffer(target);
        if (buf is null) { SetError(GL_INVALID_OPERATION); return; }
        if (offset < 0 || size < 0 || offset + size > buf.Data.Length || data.Length > size) { SetError(GL_INVALID_VALUE); return; }
        data[..(int)size].CopyTo(buf.Data.AsSpan((int)offset));
    }

    public static void glGetBufferSubData(uint target, nint offset, nint size, Span<byte> data)
    {
        var buf = BoundBuffer(target);
        if (buf is null) { SetError(GL_INVALID_OPERATION); return; }
        if (offset < 0 || size < 0 || offset + size > buf.Data.Length) { SetError(GL_INVALID_VALUE); return; }
        buf.Data.AsSpan((int)offset, (int)Math.Min(size, data.Length)).CopyTo(data);
    }

    public static void glCopyBufferSubData(uint readTarget, uint writeTarget, nint readOffset, nint writeOffset, nint size)
    {
        var src = BoundBuffer(readTarget);
        var dst = BoundBuffer(writeTarget);
        if (src is null || dst is null) { SetError(GL_INVALID_OPERATION); return; }
        if (readOffset < 0 || writeOffset < 0 || size < 0 || readOffset + size > src.Data.Length || writeOffset + size > dst.Data.Length)
        { SetError(GL_INVALID_VALUE); return; }
        if (ReferenceEquals(src, dst)) Array.Copy(src.Data, readOffset, dst.Data, writeOffset, size);
        else src.Data.AsSpan((int)readOffset, (int)size).CopyTo(dst.Data.AsSpan((int)writeOffset));
    }

    internal static BufferObject? BoundBuffer(uint target) => target switch
    {
        GL_ARRAY_BUFFER => s_buffers.GetValueOrDefault(s_boundArrayBuffer),
        GL_ELEMENT_ARRAY_BUFFER => s_buffers.GetValueOrDefault(CurrentVao.ElementBuffer),
        GL_PIXEL_PACK_BUFFER => s_buffers.GetValueOrDefault(s_boundPixelPackBuffer),
        GL_PIXEL_UNPACK_BUFFER => s_buffers.GetValueOrDefault(s_boundPixelUnpackBuffer),
        GL_UNIFORM_BUFFER => s_buffers.GetValueOrDefault(s_boundUniformBuffer),
        _ => null,
    };

    // ---------------------------------------------------------------- 顶点数组对象

    internal static VertexArrayObject CurrentVao =>
        s_boundVertexArray == 0 ? s_defaultVao : s_vaos.GetValueOrDefault(s_boundVertexArray) ?? s_defaultVao;

    public static void glGenVertexArrays(int n, Span<uint> arrays)
    {
        for (int i = 0; i < n; i++)
        {
            uint id = s_nextVao++;
            s_vaos[id] = new VertexArrayObject();
            arrays[i] = id;
        }
    }

    public static void glDeleteVertexArrays(ReadOnlySpan<uint> arrays)
    {
        foreach (uint id in arrays)
        {
            s_vaos.Remove(id);
            if (s_boundVertexArray == id) s_boundVertexArray = 0;
        }
    }

    public static void glBindVertexArray(uint array)
    {
        EnsureInitialized();
        if (array != 0 && !s_vaos.ContainsKey(array)) { SetError(GL_INVALID_OPERATION); return; }
        s_boundVertexArray = array;
    }

    public static void glEnableVertexAttribArray(uint index)
    {
        if (index >= MaxAttribs) { SetError(GL_INVALID_VALUE); return; }
        CurrentVao.Attribs[index].Enabled = true;
    }

    public static void glDisableVertexAttribArray(uint index)
    {
        if (index >= MaxAttribs) { SetError(GL_INVALID_VALUE); return; }
        CurrentVao.Attribs[index].Enabled = false;
    }

    public static void glVertexAttribPointer(uint index, int size, uint type, bool normalized, int stride, nint offset)
    {
        if (index >= MaxAttribs || size is < 1 or > 4) { SetError(GL_INVALID_VALUE); return; }
        if (type is not (GL_BYTE or GL_UNSIGNED_BYTE or GL_SHORT or GL_UNSIGNED_SHORT or GL_INT or GL_UNSIGNED_INT or GL_FLOAT))
        { SetError(GL_INVALID_ENUM); return; }
        ref var a = ref CurrentVao.Attribs[index];
        a.Size = size; a.Type = type; a.Normalized = normalized; a.Stride = stride; a.Offset = offset;
        a.Integer = false;
        a.Buffer = s_boundArrayBuffer;
    }

    public static void glVertexAttribIPointer(uint index, int size, uint type, int stride, nint offset)
    {
        if (index >= MaxAttribs || size is < 1 or > 4) { SetError(GL_INVALID_VALUE); return; }
        if (type is not (GL_BYTE or GL_UNSIGNED_BYTE or GL_SHORT or GL_UNSIGNED_SHORT or GL_INT or GL_UNSIGNED_INT))
        { SetError(GL_INVALID_ENUM); return; }
        ref var a = ref CurrentVao.Attribs[index];
        a.Size = size; a.Type = type; a.Normalized = false; a.Stride = stride; a.Offset = offset;
        a.Integer = true;
        a.Buffer = s_boundArrayBuffer;
    }

    public static void glVertexAttribDivisor(uint index, uint divisor)
    {
        if (index >= MaxAttribs) { SetError(GL_INVALID_VALUE); return; }
        CurrentVao.Divisors[index] = (int)divisor;
    }

    // ---------------------------------------------------------------- 纹理

    public static void glGenTextures(int n, Span<uint> textures)
    {
        for (int i = 0; i < n; i++)
        {
            uint id = s_nextTexture++;
            s_textures[id] = new TextureObject();
            textures[i] = id;
        }
    }

    public static void glDeleteTextures(ReadOnlySpan<uint> textures)
    {
        foreach (uint id in textures)
        {
            s_textures.Remove(id);
            for (int u = 0; u < MaxTextureUnits; u++)
                if (s_boundTextures[u] == id) { s_boundTextures[u] = 0; s_textureUnits[u] = null!; }
        }
    }

    public static void glActiveTexture(uint texture)
    {
        if (texture < GL_TEXTURE0 || texture >= GL_TEXTURE0 + MaxTextureUnits) { SetError(GL_INVALID_ENUM); return; }
        s_activeTextureUnit = (int)(texture - GL_TEXTURE0);
    }

    public static void glBindTexture(uint target, uint texture)
    {
        EnsureInitialized();
        if (target != GL_TEXTURE_2D) { SetError(GL_INVALID_ENUM); return; }
        if (texture != 0 && !s_textures.ContainsKey(texture)) { SetError(GL_INVALID_OPERATION); return; }
        s_boundTextures[s_activeTextureUnit] = texture;
        s_textureUnits[s_activeTextureUnit] = s_textures.GetValueOrDefault(texture)!;
    }

    private static TextureObject? BoundTexture(uint target) =>
        target == GL_TEXTURE_2D ? s_textures.GetValueOrDefault(s_boundTextures[s_activeTextureUnit]) : null;

    public static void glTexImage2D(uint target, int level, int internalformat, int width, int height, int border, uint format, uint type, ReadOnlySpan<byte> pixels)
    {
        var tex = BoundTexture(target);
        if (tex is null) { SetError(GL_INVALID_OPERATION); return; }
        if (level != 0 || border != 0 || width <= 0 || height <= 0) { SetError(GL_INVALID_VALUE); return; }
        if (internalformat != (int)GL_RGBA8 || format != GL_RGBA || type != GL_UNSIGNED_BYTE)
        {
            // 当前软件实现只支持 RGBA8 存储
            if (internalformat is not ((int)GL_R8 or (int)GL_RGBA8) || type != GL_UNSIGNED_BYTE || (format != GL_RGBA && format != GL_RED && format != GL_RGB))
            { SetError(GL_INVALID_ENUM); return; }
        }
        int need = width * height * 4;
        if (tex.Pixels.Length != need) tex.Pixels = new byte[need];
        tex.Width = width; tex.Height = height; tex.InternalFormat = GL_RGBA8;

        if (format == GL_RGBA && pixels.Length >= need)
        {
            pixels[..need].CopyTo(tex.Pixels);
        }
        else if (pixels.Length > 0)
        {
            int srcCh = format == GL_RED ? 1 : format == GL_RGB ? 3 : 4;
            if (pixels.Length < width * height * srcCh) { SetError(GL_INVALID_VALUE); return; }
            for (int i = 0; i < width * height; i++)
            {
                byte r = pixels[i * srcCh];
                byte g = srcCh >= 3 ? pixels[i * srcCh + 1] : r;
                byte b = srcCh >= 3 ? pixels[i * srcCh + 2] : r;
                byte a = srcCh == 4 ? pixels[i * srcCh + 3] : (byte)255;
                tex.Pixels[i * 4] = r; tex.Pixels[i * 4 + 1] = g; tex.Pixels[i * 4 + 2] = b; tex.Pixels[i * 4 + 3] = a;
            }
        }
    }

    public static void glTexImage2D(uint target, int level, int internalformat, int width, int height, int border, uint format, uint type)
        => glTexImage2D(target, level, internalformat, width, height, border, format, type, ReadOnlySpan<byte>.Empty);

    public static void glTexStorage2D(uint target, int levels, uint internalformat, int width, int height)
    {
        var tex = BoundTexture(target);
        if (tex is null) { SetError(GL_INVALID_OPERATION); return; }
        if (levels < 1 || width <= 0 || height <= 0) { SetError(GL_INVALID_VALUE); return; }
        tex.Width = width; tex.Height = height; tex.InternalFormat = GL_RGBA8;
        tex.Pixels = new byte[width * height * 4];
    }

    public static void glTexSubImage2D(uint target, int level, int xoffset, int yoffset, int width, int height, uint format, uint type, ReadOnlySpan<byte> pixels)
    {
        var tex = BoundTexture(target);
        if (tex is null) { SetError(GL_INVALID_OPERATION); return; }
        if (!tex.Allocated || level != 0) { SetError(GL_INVALID_OPERATION); return; }
        if (xoffset < 0 || yoffset < 0 || width < 0 || height < 0 || xoffset + width > tex.Width || yoffset + height > tex.Height)
        { SetError(GL_INVALID_VALUE); return; }
        int srcCh = format == GL_RED ? 1 : format == GL_RGB ? 3 : 4;
        if (pixels.Length < width * height * srcCh) { SetError(GL_INVALID_VALUE); return; }
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int si = (y * width + x) * srcCh;
            int di = ((y + yoffset) * tex.Width + (x + xoffset)) * 4;
            byte r = pixels[si], g = srcCh >= 3 ? pixels[si + 1] : r, b = srcCh >= 3 ? pixels[si + 2] : r;
            byte a = srcCh == 4 ? pixels[si + 3] : (byte)255;
            tex.Pixels[di] = r; tex.Pixels[di + 1] = g; tex.Pixels[di + 2] = b; tex.Pixels[di + 3] = a;
        }
    }

    public static void glTexParameteri(uint target, uint pname, int param)
    {
        var tex = BoundTexture(target);
        if (tex is null) { SetError(GL_INVALID_OPERATION); return; }
        switch (pname)
        {
            case GL_TEXTURE_MIN_FILTER: tex.MinFilter = (uint)param; break;
            case GL_TEXTURE_MAG_FILTER: tex.MagFilter = (uint)param; break;
            case GL_TEXTURE_WRAP_S: tex.WrapS = (uint)param; break;
            case GL_TEXTURE_WRAP_T: tex.WrapT = (uint)param; break;
            default: SetError(GL_INVALID_ENUM); break;
        }
    }

    public static void glGenerateMipmap(uint target) { /* 当前只实现 level 0，mipmap 采样按 level 0 处理 */ }

    // ---------------------------------------------------------------- 渲染缓冲 / 帧缓冲

    public static void glGenRenderbuffers(int n, Span<uint> renderbuffers)
    {
        for (int i = 0; i < n; i++)
        {
            uint id = s_nextRenderbuffer++;
            s_renderbuffers[id] = new RenderbufferObject();
            renderbuffers[i] = id;
        }
    }

    public static void glDeleteRenderbuffers(ReadOnlySpan<uint> renderbuffers)
    {
        foreach (uint id in renderbuffers) s_renderbuffers.Remove(id);
    }

    public static void glBindRenderbuffer(uint target, uint renderbuffer)
    {
        if (target != GL_RENDERBUFFER) { SetError(GL_INVALID_ENUM); return; }
        if (renderbuffer != 0 && !s_renderbuffers.ContainsKey(renderbuffer)) { SetError(GL_INVALID_OPERATION); return; }
        s_boundRenderbuffer = renderbuffer;
    }

    public static void glRenderbufferStorage(uint target, uint internalformat, int width, int height)
    {
        if (target != GL_RENDERBUFFER) { SetError(GL_INVALID_ENUM); return; }
        var rb = s_renderbuffers.GetValueOrDefault(s_boundRenderbuffer);
        if (rb is null) { SetError(GL_INVALID_OPERATION); return; }
        if (width < 0 || height < 0 || width > 16384 || height > 16384) { SetError(GL_INVALID_VALUE); return; }
        rb.Width = width; rb.Height = height; rb.InternalFormat = internalformat;
        rb.Color = null; rb.Depth = null;
        switch (internalformat)
        {
            case GL_DEPTH_COMPONENT:
            case GL_DEPTH_COMPONENT16:
            case GL_DEPTH_COMPONENT24:
                rb.Depth = new float[width * height];
                break;
            case GL_RGBA8:
            case GL_R8:
                rb.Color = new byte[width * height * 4];
                break;
            default:
                SetError(GL_INVALID_ENUM);
                break;
        }
    }

    public static void glGenFramebuffers(int n, Span<uint> framebuffers)
    {
        for (int i = 0; i < n; i++)
        {
            uint id = s_nextFramebuffer++;
            s_framebuffers[id] = new FramebufferObject();
            framebuffers[i] = id;
        }
    }

    public static void glDeleteFramebuffers(ReadOnlySpan<uint> framebuffers)
    {
        foreach (uint id in framebuffers)
        {
            s_framebuffers.Remove(id);
            if (s_drawFramebuffer == id) s_drawFramebuffer = 0;
            if (s_readFramebuffer == id) s_readFramebuffer = 0;
        }
    }

    public static void glBindFramebuffer(uint target, uint framebuffer)
    {
        EnsureInitialized();
        if (framebuffer != 0 && !s_framebuffers.ContainsKey(framebuffer)) { SetError(GL_INVALID_OPERATION); return; }
        switch (target)
        {
            case GL_FRAMEBUFFER: s_drawFramebuffer = framebuffer; s_readFramebuffer = framebuffer; break;
            case GL_DRAW_FRAMEBUFFER: s_drawFramebuffer = framebuffer; break;
            case GL_READ_FRAMEBUFFER: s_readFramebuffer = framebuffer; break;
            default: SetError(GL_INVALID_ENUM); break;
        }
    }

    internal static FramebufferObject GetFramebuffer(uint id) =>
        id == 0 ? s_defaultFramebuffer : s_framebuffers.GetValueOrDefault(id) ?? s_defaultFramebuffer;

    internal static FramebufferObject CurrentDrawFramebuffer => GetFramebuffer(s_drawFramebuffer);
    internal static FramebufferObject CurrentReadFramebuffer => GetFramebuffer(s_readFramebuffer);

    public static void glFramebufferTexture2D(uint target, uint attachment, uint textarget, uint texture, int level)
    {
        if (target is not (GL_FRAMEBUFFER or GL_DRAW_FRAMEBUFFER or GL_READ_FRAMEBUFFER)) { SetError(GL_INVALID_ENUM); return; }
        if (level != 0) { SetError(GL_INVALID_VALUE); return; }
        var fb = GetFramebuffer(target == GL_READ_FRAMEBUFFER ? s_readFramebuffer : s_drawFramebuffer);
        var tex = texture == 0 ? null : s_textures.GetValueOrDefault(texture);
        if (texture != 0 && tex is null) { SetError(GL_INVALID_OPERATION); return; }
        switch (attachment)
        {
            case GL_COLOR_ATTACHMENT0: fb.ColorTexture = tex; fb.ColorRenderbuffer = null; break;
            case GL_DEPTH_ATTACHMENT: fb.DepthTexture = tex; fb.DepthRenderbuffer = null; break;
            default: SetError(GL_INVALID_ENUM); break;
        }
    }

    public static void glFramebufferRenderbuffer(uint target, uint attachment, uint renderbuffertarget, uint renderbuffer)
    {
        if (target is not (GL_FRAMEBUFFER or GL_DRAW_FRAMEBUFFER or GL_READ_FRAMEBUFFER)) { SetError(GL_INVALID_ENUM); return; }
        var fb = GetFramebuffer(target == GL_READ_FRAMEBUFFER ? s_readFramebuffer : s_drawFramebuffer);
        var rb = renderbuffer == 0 ? null : s_renderbuffers.GetValueOrDefault(renderbuffer);
        if (renderbuffer != 0 && rb is null) { SetError(GL_INVALID_OPERATION); return; }
        switch (attachment)
        {
            case GL_COLOR_ATTACHMENT0: fb.ColorRenderbuffer = rb; fb.ColorTexture = null; break;
            case GL_DEPTH_ATTACHMENT: fb.DepthRenderbuffer = rb; fb.DepthTexture = null; break;
            default: SetError(GL_INVALID_ENUM); break;
        }
    }

    public static uint glCheckFramebufferStatus(uint target)
    {
        var fb = GetFramebuffer(target == GL_READ_FRAMEBUFFER ? s_readFramebuffer : s_drawFramebuffer);
        if (ReferenceEquals(fb, s_defaultFramebuffer)) return GL_FRAMEBUFFER_COMPLETE;
        bool hasColor = fb.ColorTexture is not null || fb.ColorRenderbuffer is not null;
        bool hasDepth = fb.DepthRenderbuffer is not null || fb.DepthTexture is not null;
        if (!hasColor && !hasDepth) return GL_FRAMEBUFFER_INCOMPLETE_MISSING_ATTACHMENT;
        if (hasColor)
        {
            bool ok = fb.ColorTexture is not null ? fb.ColorTexture.Allocated : fb.ColorRenderbuffer!.Allocated;
            if (!ok) return GL_FRAMEBUFFER_INCOMPLETE_ATTACHMENT;
        }
        if (hasDepth)
        {
            bool ok = fb.DepthTexture is not null ? fb.DepthTexture.Allocated : fb.DepthRenderbuffer!.Allocated;
            if (!ok) return GL_FRAMEBUFFER_INCOMPLETE_ATTACHMENT;
        }
        return GL_FRAMEBUFFER_COMPLETE;
    }
}
