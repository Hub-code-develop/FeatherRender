// SPDX-License-Identifier: MIT
namespace FeatherRender.Glsl;

/// <summary>复合赋值与 GLSL 内建数学函数的实现。</summary>
public static unsafe partial class GlslOps
{
    /// <summary>复合赋值：op 形如 "+="、"<<="、"*=" ……</summary>
    public static Value ApplyCompound(in Value a, in Value b, string op)
    {
        string core = op[..^1];
        return core switch
        {
            "*" => Mul(a, b),
            "&" or "|" or "^" or "<<" or ">>" => BitOp(a, b, core),
            _ => Arith(a, b, core[0]),
        };
    }

    public static int SwizzleSlot(char c) => c switch
    {
        'x' or 'r' or 's' => 0,
        'y' or 'g' or 't' => 1,
        'z' or 'b' or 'p' => 2,
        'w' or 'a' or 'q' => 3,
        _ => -1,
    };

    private static float Pick(in Value v, int i)
    {
        int n = WidthOf(v.Type);
        return v.F[n == 1 ? 0 : i % n];
    }

    private static Value UnaryMap(VType rt, in Value x, int op)
    {
        var r = default(Value);
        r.Type = rt;
        int n = WidthOf(rt);
        for (int i = 0; i < n; i++)
        {
            float v = Pick(x, i);
            r.F[i] = op switch
            {
                0 => MathF.Abs(v),
                1 => MathF.Floor(v),
                2 => v - MathF.Floor(v),
                3 => MathF.Sin(v),
                4 => MathF.Cos(v),
                5 => MathF.Sqrt(v),
                6 => MathF.Floor(v + 0.5f),
                7 => MathF.Ceiling(v),
                8 => v < 0f ? MathF.Ceiling(v) : MathF.Floor(v),
                9 => v > 0f ? 1f : v < 0f ? -1f : 0f,
                10 => MathF.Tan(v),
                11 => MathF.Asin(v),
                12 => MathF.Acos(v),
                13 => MathF.Exp(v),
                14 => MathF.Log(v),
                15 => MathF.Pow(2f, v),
                16 => MathF.Log2(v),
                17 => 1f / MathF.Sqrt(v),
                18 => v * (MathF.PI / 180f),
                _ => v * (180f / MathF.PI),
            };
        }
        return r;
    }

    private static Value BinaryMap(VType rt, in Value a, in Value b, int op)
    {
        var r = default(Value);
        r.Type = rt;
        int n = WidthOf(rt);
        for (int i = 0; i < n; i++)
        {
            float x = Pick(a, i), y = Pick(b, i);
            r.F[i] = op switch
            {
                0 => MathF.Min(x, y),
                1 => MathF.Max(x, y),
                2 => MathF.Pow(x, y),
                3 => x >= y ? 1f : 0f,
                4 => x - y * MathF.Floor(x / y),
                5 => MathF.Atan2(x, y),
                _ => 0f,
            };
        }
        return r;
    }

    public static Value Builtin(string name, ReadOnlySpan<Value> a, BuiltinExpr node, ExecContext c)
    {
        VType rt = node.Type;
        switch (name)
        {
            case "abs": return UnaryMap(rt, a[0], 0);
            case "floor": return UnaryMap(rt, a[0], 1);
            case "fract": return UnaryMap(rt, a[0], 2);
            case "sin": return UnaryMap(rt, a[0], 3);
            case "cos": return UnaryMap(rt, a[0], 4);
            case "sqrt": return UnaryMap(rt, a[0], 5);
            case "round": return UnaryMap(rt, a[0], 6);
            case "ceil": return UnaryMap(rt, a[0], 7);
            case "trunc": return UnaryMap(rt, a[0], 8);
            case "sign": return UnaryMap(rt, a[0], 9);
            case "tan": return UnaryMap(rt, a[0], 10);
            case "asin": return UnaryMap(rt, a[0], 11);
            case "acos": return UnaryMap(rt, a[0], 12);
            case "exp": return UnaryMap(rt, a[0], 13);
            case "log": return UnaryMap(rt, a[0], 14);
            case "exp2": return UnaryMap(rt, a[0], 15);
            case "log2": return UnaryMap(rt, a[0], 16);
            case "inversesqrt": return UnaryMap(rt, a[0], 17);
            case "radians": return UnaryMap(rt, a[0], 18);
            case "degrees": return UnaryMap(rt, a[0], 19);
            case "min": return BinaryMap(rt, a[0], a[1], 0);
            case "max": return BinaryMap(rt, a[0], a[1], 1);
            case "pow": return BinaryMap(rt, a[0], a[1], 2);
            case "step": return BinaryMap(rt, a[1], a[0], 3);
            case "mod": return BinaryMap(rt, a[0], a[1], 4);
            case "atan": return a.Length >= 2 ? BinaryMap(rt, a[0], a[1], 5) : UnaryMap(rt, a[0], 10);
            case "clamp":
            {
                var r = default(Value);
                r.Type = rt;
                int n = WidthOf(rt);
                for (int i = 0; i < n; i++)
                {
                    float lo = Pick(a[1], i), hi = Pick(a[2], i);
                    r.F[i] = MathF.Min(MathF.Max(Pick(a[0], i), lo), hi);
                }
                return r;
            }
            case "mix":
            {
                var r = default(Value);
                r.Type = rt;
                int n = WidthOf(rt);
                for (int i = 0; i < n; i++)
                {
                    float t = Pick(a[2], i);
                    r.F[i] = Pick(a[0], i) * (1f - t) + Pick(a[1], i) * t;
                }
                return r;
            }
            case "smoothstep":
            {
                var r = default(Value);
                r.Type = rt;
                int n = WidthOf(rt);
                for (int i = 0; i < n; i++)
                {
                    float e0 = Pick(a[0], i), e1 = Pick(a[1], i), x = Pick(a[2], i);
                    float t = MathF.Min(MathF.Max((x - e0) / (e1 - e0), 0f), 1f);
                    r.F[i] = t * t * (3f - 2f * t);
                }
                return r;
            }
            case "dot":
            {
                float s = 0;
                int n = a[0].Count;
                for (int i = 0; i < n; i++) s += a[0].F[i] * a[1].F[i];
                return Value.Float(s);
            }
            case "length":
            {
                float s = 0;
                int n = a[0].Count;
                for (int i = 0; i < n; i++) s += a[0].F[i] * a[0].F[i];
                return Value.Float(MathF.Sqrt(s));
            }
            case "distance":
            {
                float s = 0;
                int n = a[0].Count;
                for (int i = 0; i < n; i++) { float d = a[0].F[i] - a[1].F[i]; s += d * d; }
                return Value.Float(MathF.Sqrt(s));
            }
            case "normalize":
            {
                float s = 0;
                int n = a[0].Count;
                for (int i = 0; i < n; i++) s += a[0].F[i] * a[0].F[i];
                float len = MathF.Sqrt(s);
                var r = a[0];
                if (len > 0f) for (int i = 0; i < n; i++) r.F[i] /= len;
                return r;
            }
            case "cross":
            {
                float ax = a[0].F[0], ay = a[0].F[1], az = a[0].F[2];
                float bx = a[1].F[0], by = a[1].F[1], bz = a[1].F[2];
                return Value.Vec3(ay * bz - az * by, az * bx - ax * bz, ax * by - ay * bx);
            }
            default:
                throw new InvalidOperationException($"不支持的 GLSL 内建函数：{name}");
        }
    }
}
