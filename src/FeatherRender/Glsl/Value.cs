// SPDX-License-Identifier: MIT
using System.Runtime.CompilerServices;

namespace FeatherRender.Glsl;

/// <summary>GLSL 值类型（只覆盖 OpenGL 3.3 core 里渲染管线需要的部分，后续按需扩展）。</summary>
public enum VType : byte
{
    Float, Vec2, Vec3, Vec4,
    Int, IVec2, IVec3, IVec4,
    Bool,
    Mat2, Mat3, Mat4,
    Sampler2D,
    Void,
}

/// <summary>
/// 一个 GLSL 标量 / 向量 / 矩阵值。寄存器式的定长结构（16 个 float），不产生托管分配。
/// 矩阵按列主序存放：<c>F[col * N + row]</c>；整型与布尔也以 float 存放（整数值精确到 2^24）。
/// </summary>
public unsafe struct Value
{
    public VType Type;
    public fixed float F[16];

    public int Count => Type switch
    {
        VType.Float or VType.Int or VType.Bool or VType.Sampler2D => 1,
        VType.Vec2 or VType.IVec2 => 2,
        VType.Vec3 or VType.IVec3 => 3,
        VType.Vec4 or VType.IVec4 => 4,
        VType.Mat2 => 4,
        VType.Mat3 => 9,
        VType.Mat4 => 16,
        _ => 0,
    };

    /// <summary>向量的分量数（标量为 1，矩阵为其边长）。</summary>
    public int Width => Type switch
    {
        VType.Float or VType.Int or VType.Bool or VType.Sampler2D => 1,
        VType.Vec2 or VType.IVec2 or VType.Mat2 => 2,
        VType.Vec3 or VType.IVec3 or VType.Mat3 => 3,
        VType.Vec4 or VType.IVec4 or VType.Mat4 => 4,
        _ => 0,
    };

    public bool IsMatrix => Type is VType.Mat2 or VType.Mat3 or VType.Mat4;
    public bool IsVector => Type is VType.Vec2 or VType.Vec3 or VType.Vec4 or VType.IVec2 or VType.IVec3 or VType.IVec4;
    public bool IsInt => Type is VType.Int or VType.IVec2 or VType.IVec3 or VType.IVec4;
    public bool IsBool => Type == VType.Bool;

    public float this[int i]
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => F[i];
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        set => F[i] = value;
    }

    public int IntAt(int i) => (int)F[i];
    public bool Bool => F[0] != 0f;

    // ------------------------------------------------------------ 构造

    public static Value Float(float x) { var v = default(Value); v.Type = VType.Float; v.F[0] = x; return v; }
    public static Value Int(int x) { var v = default(Value); v.Type = VType.Int; v.F[0] = x; return v; }
    public static Value Boolv(bool b) { var v = default(Value); v.Type = VType.Bool; v.F[0] = b ? 1 : 0; return v; }
    public static Value Vec2(float x, float y) { var v = default(Value); v.Type = VType.Vec2; v.F[0] = x; v.F[1] = y; return v; }
    public static Value Vec3(float x, float y, float z) { var v = default(Value); v.Type = VType.Vec3; v.F[0] = x; v.F[1] = y; v.F[2] = z; return v; }
    public static Value Vec4(float x, float y, float z, float w) { var v = default(Value); v.Type = VType.Vec4; v.F[0] = x; v.F[1] = y; v.F[2] = z; v.F[3] = w; return v; }
    public static Value Sampler(int unit) { var v = default(Value); v.Type = VType.Sampler2D; v.F[0] = unit; return v; }

    public static Value Zero(VType t)
    {
        var v = default(Value);
        v.Type = t;
        return v;
    }

    public static Value Splat(VType t, float x)
    {
        var v = default(Value);
        v.Type = t;
        int n = v.Count;
        for (int i = 0; i < n; i++) v.F[i] = x;
        return v;
    }

    public static VType ScalarOf(VType t) => t switch
    {
        VType.IVec2 or VType.IVec3 or VType.IVec4 or VType.Int => VType.Int,
        VType.Bool => VType.Bool,
        VType.Sampler2D => VType.Sampler2D,
        _ => VType.Float,
    };

    public static VType VectorOf(VType scalar, int n) => scalar switch
    {
        VType.Int => n switch { 2 => VType.IVec2, 3 => VType.IVec3, _ => VType.IVec4 },
        VType.Bool => VType.Bool,
        _ => n switch { 2 => VType.Vec2, 3 => VType.Vec3, _ => VType.Vec4 },
    };

    public static int CountOf(VType t) => t switch
    {
        VType.Float or VType.Int or VType.Bool or VType.Sampler2D => 1,
        VType.Vec2 or VType.IVec2 or VType.Mat2 => 2,
        VType.Vec3 or VType.IVec3 or VType.Mat3 => 3,
        VType.Vec4 or VType.IVec4 or VType.Mat4 => 4,
        _ => 1,
    };

    public static VType MatOf(int n) => n switch { 2 => VType.Mat2, 3 => VType.Mat3, _ => VType.Mat4 };

    /// <summary>把任意数值转换到目标类型（同宽度逐分量；标量广播到向量；整数↔浮点互转）。</summary>
    /// <summary>把任意数值转换到目标类型（同宽度逐分量；标量广播到向量；整数↔浮点互转）。</summary>
    public static Value Coerce(in Value src, VType target)
    {
        if (src.Type == target) return src;
        if (target == VType.Sampler2D) return Sampler((int)src.F[0]);
        if (target == VType.Float || target == VType.Int)
            return target == VType.Float ? Float(src.F[0]) : Int((int)src.F[0]);
        if (target == VType.Bool)
            return Boolv(src.F[0] != 0f);
        var r = default(Value);
        r.Type = target;
        int n = r.Count;
        int srcN = src.Count;
        bool toInt = target is VType.IVec2 or VType.IVec3 or VType.IVec4;
        for (int i = 0; i < n; i++)
        {
            float x = srcN == 1 ? src.F[0] : src.F[i % srcN];
            r.F[i] = toInt ? (int)x : x;
        }
        return r;
    }
}

/// <summary>GLSL 运算符与内建函数，统一在 <see cref="Value"/> 上实现。</summary>
public static unsafe partial class GlslOps
{
    public static bool SameShape(VType a, VType b)
    {
        int wa = WidthOf(a), wb = WidthOf(b);
        return wa == wb && IsIntType(a) == IsIntType(b);
    }

    public static bool IsIntType(VType t) => t is VType.Int or VType.IVec2 or VType.IVec3 or VType.IVec4;
    public static bool IsFloatType(VType t) => t is VType.Float or VType.Vec2 or VType.Vec3 or VType.Vec4;

    public static int WidthOf(VType t) => t switch
    {
        VType.Float or VType.Int or VType.Bool or VType.Sampler2D => 1,
        VType.Vec2 or VType.IVec2 or VType.Mat2 => 2,
        VType.Vec3 or VType.IVec3 or VType.Mat3 => 3,
        VType.Vec4 or VType.IVec4 or VType.Mat4 => 4,
        _ => 1,
    };

    public static VType BinaryResult(VType l, VType r)
    {
        int w = Math.Max(WidthOf(l), WidthOf(r));
        bool isInt = IsIntType(l) && IsIntType(r);
        return Vector(w, isInt);
    }

    private static VType Vector(int w, bool isInt)
    {
        if (w == 1) return isInt ? VType.Int : VType.Float;
        if (isInt) return w == 2 ? VType.IVec2 : w == 3 ? VType.IVec3 : VType.IVec4;
        return w == 2 ? VType.Vec2 : w == 3 ? VType.Vec3 : VType.Vec4;
    }

    private static void Broadcast(in Value v, int i, out float x)
    {
        int n = WidthOf(v.Type);
        x = v.F[n == 1 ? 0 : i % n];
    }

    public static Value Arith(in Value a, in Value b, char op)
    {
        var res = default(Value);
        bool isInt = IsIntType(a.Type) && IsIntType(b.Type);
        int w = Math.Max(WidthOf(a.Type), WidthOf(b.Type));
        res.Type = Vector(w, isInt);
        for (int i = 0; i < w; i++)
        {
            Broadcast(a, i, out float x);
            Broadcast(b, i, out float y);
            if (isInt)
            {
                int xi = (int)x, yi = (int)y;
                res.F[i] = op switch
                {
                    '+' => xi + yi,
                    '-' => xi - yi,
                    '*' => xi * yi,
                    '/' => yi == 0 ? 0 : xi / yi,
                    '%' => yi == 0 ? 0 : xi % yi,
                    _ => 0,
                };
            }
            else
            {
                res.F[i] = op switch
                {
                    '+' => x + y,
                    '-' => x - y,
                    '*' => x * y,
                    '/' => y == 0f ? 0f : x / y,
                    _ => 0f,
                };
            }
        }
        return res;
    }

    /// <summary>整型按位 / 移位运算。操作数须为整型标量或向量。</summary>
    public static Value BitOp(in Value a, in Value b, string op)
    {
        int w = Math.Max(WidthOf(a.Type), WidthOf(b.Type));
        bool isInt = IsIntType(a.Type) || IsIntType(b.Type);
        var res = default(Value);
        res.Type = Vector(w, isInt);
        for (int i = 0; i < w; i++)
        {
            Broadcast(a, i, out float x);
            Broadcast(b, i, out float y);
            int xi = (int)x, yi = (int)y;
            res.F[i] = op switch
            {
                "&" => xi & yi,
                "|" => xi | yi,
                "^" => xi ^ yi,
                "<<" => xi << yi,
                ">>" => xi >> yi,
                _ => 0,
            };
        }
        return res;
    }

    public static Value BitNot(in Value a)
    {
        var r = a;
        int n = WidthOf(a.Type);
        for (int i = 0; i < n; i++) r.F[i] = ~(int)r.F[i];
        return r;
    }

    public static Value Negate(in Value a)
    {
        var r = a;
        int n = WidthOf(a.Type);
        for (int i = 0; i < n; i++) r.F[i] = -r.F[i];
        return r;
    }

    public static Value Mul(in Value a, in Value b)
    {
        // 矩阵参与时走矩阵规则
        if (a.IsMatrix || b.IsMatrix) return MatMul(a, b);
        return Arith(a, b, '*');
    }

    private static Value MatMul(in Value a, in Value b)
    {
        if (a.IsMatrix && b.IsMatrix)
        {
            int n = a.Width;
            var r = default(Value);
            r.Type = a.Type;
            for (int col = 0; col < n; col++)
            for (int row = 0; row < n; row++)
            {
                float s = 0;
                for (int k = 0; k < n; k++) s += a.F[k * n + row] * b.F[col * n + k];
                r.F[col * n + row] = s;
            }
            return r;
        }
        if (a.IsMatrix)
        {
            int n = a.Width;
            if (b.IsVector)
            {
                var r = default(Value);
                r.Type = Vector(n, false);
                for (int row = 0; row < n; row++)
                {
                    float s = 0;
                    for (int k = 0; k < n; k++) s += a.F[k * n + row] * b.F[k];
                    r.F[row] = s;
                }
                return r;
            }
            // 矩阵 * 标量
            var m = a;
            for (int i = 0; i < n * n; i++) m.F[i] *= b.F[0];
            return m;
        }
        // 向量 * 矩阵（行向量）
        {
            int n = b.Width;
            var r = default(Value);
            r.Type = Vector(n, false);
            for (int col = 0; col < n; col++)
            {
                float s = 0;
                for (int k = 0; k < n; k++) s += a.F[k] * b.F[col * n + k];
                r.F[col] = s;
            }
            return r;
        }
    }

    /// <summary>比较运算，结果恒为 bool 标量（向量比较不支持）。</summary>
    public static Value Compare(in Value a, in Value b, string op)
    {
        float x = a.F[0], y = b.F[0];
        bool r = op switch
        {
            "<" => x < y,
            ">" => x > y,
            "<=" => x <= y,
            ">=" => x >= y,
            "==" => x == y,
            "!=" => x != y,
            _ => false,
        };
        return Value.Boolv(r);
    }

    /// <summary>构造：按目标类型从若干参数拼出向量 / 矩阵。</summary>
    public static Value Construct(VType target, ReadOnlySpan<Value> args)
    {
        if (target is VType.Float or VType.Int or VType.Bool)
        {
            float x = args.Length > 0 ? args[0].F[0] : 0f;
            return target == VType.Float ? Value.Float(x) : target == VType.Int ? Value.Int((int)x) : Value.Boolv(x != 0f);
        }

        var r = default(Value);
        r.Type = target;
        int n = r.Count;

        if (target is VType.Mat2 or VType.Mat3 or VType.Mat4)
        {
            if (args.Length == 1)
            {
                // mat4(x) → 对角矩阵
                float d = args[0].F[0];
                int side = target == VType.Mat2 ? 2 : target == VType.Mat3 ? 3 : 4;
                for (int i = 0; i < side; i++) r.F[i * side + i] = d;
                return r;
            }
            int idx = 0;
            foreach (var a in args)
            {
                int an = a.Count;
                for (int i = 0; i < an && idx < n; i++) r.F[idx++] = a.F[i];
            }
            return r;
        }

        bool toInt = target is VType.IVec2 or VType.IVec3 or VType.IVec4;
        if (args.Length == 1 && WidthOf(args[0].Type) == 1 && !args[0].IsMatrix)
        {
            // vec3(0.5) 这样的单标量构造：广播到所有分量（GLSL 语义）
            float x = args[0].F[0];
            for (int i = 0; i < n; i++) r.F[i] = toInt ? (int)x : x;
            return r;
        }
        int pos = 0;
        foreach (var a in args)
        {
            int an = Math.Min(a.Count, 16);
            bool scalar = WidthOf(a.Type) == 1 && !a.IsMatrix;
            if (scalar)
            {
                // 标量只填一个位置
                if (pos < n) r.F[pos++] = toInt ? (int)a.F[0] : a.F[0];
                continue;
            }
            for (int i = 0; i < an && pos < n; i++) r.F[pos++] = toInt ? (int)a.F[i] : a.F[i];
        }
        return r;
    }

    private static int SwizzleIndex(char c) => c switch
    {
        'x' or 'r' or 's' => 0,
        'y' or 'g' or 't' => 1,
        'z' or 'b' or 'p' => 2,
        'w' or 'a' or 'q' => 3,
        _ => -1,
    };

    public static Value Swizzle(in Value src, ReadOnlySpan<char> sw)
    {
        if (sw.Length == 1 && !src.IsVector)
            return src;
        bool isInt = IsIntType(src.Type);
        int n = sw.Length;
        var r = default(Value);
        r.Type = n == 1 ? (isInt ? VType.Int : VType.Float) : Vector(n, isInt);
        for (int i = 0; i < n; i++) r.F[i] = src.F[SwizzleIndex(sw[i])];
        return r;
    }
}
