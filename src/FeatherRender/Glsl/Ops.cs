// SPDX-License-Identifier: MIT
namespace FeatherRender.Glsl;

/// <summary>复合赋值与 GLSL 内建数学函数的实现。</summary>
public static unsafe partial class GlslOps
{
    public static Value BinaryApply(char op, in Value a, in Value b) => op == '*' ? Mul(a, b) : Arith(a, b, op);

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
                _ => MathF.Sqrt(v),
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
                _ => MathF.Pow(x, y),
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
            case "min": return BinaryMap(rt, a[0], a[1], 0);
            case "max": return BinaryMap(rt, a[0], a[1], 1);
            case "pow": return BinaryMap(rt, a[0], a[1], 2);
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
            default:
                throw new InvalidOperationException($"不支持的 GLSL 内建函数：{name}");
        }
    }
}
