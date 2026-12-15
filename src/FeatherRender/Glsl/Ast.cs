// SPDX-License-Identifier: MIT
using static FeatherRender.GL;

namespace FeatherRender.Glsl;

public enum RefKind : byte { Local, Uniform, Input, Output, GlPosition, FragCoord, VertexId, InstanceId }

public readonly struct VarRef
{
    public readonly RefKind Kind;
    public readonly int Index;
    public readonly VType Type;
    public VarRef(RefKind kind, int index, VType type) { Kind = kind; Index = index; Type = type; }
}

/// <summary>编译后的着色器可执行体。语句 / 表达式树直接解释执行，顶点逐点、片元逐像素。</summary>
public sealed class CompiledShader
{
    public bool IsVertex;
    public VType[] InputTypes = [];
    public string[] InputNames = [];
    public VType[] OutputTypes = [];
    public string[] OutputNames = [];
    public VType[] UniformTypes = [];
    public string[] UniformNames = [];
    /// <summary>顶点输入名 → 属性 location（仅顶点着色器有效）。</summary>
    public Dictionary<string, int> AttributeLocations = new();
    public BlockStmt Main = null!;
    public int LocalCount;
}

/// <summary>一次着色器调用的执行上下文（复用，不随顶点 / 像素重新分配）。</summary>
public sealed class ExecContext
{
    public Value[] Locals = [];
    public Value[] Uniforms = [];
    public Value[] Inputs = [];
    public Value[] Outputs = [];
    internal TextureObject[]? TextureUnits;
    public Value GlPosition;
    public Value FragCoord;
    public int VertexId;
    public int InstanceId;
    public bool Returned;

    public void ClearLocals() => Array.Clear(Locals, 0, Locals.Length);

    public Value Load(in VarRef r) => r.Kind switch
    {
        RefKind.Local => Locals[r.Index],
        RefKind.Uniform => Uniforms[r.Index],
        RefKind.Input => Inputs[r.Index],
        RefKind.Output => Outputs[r.Index],
        RefKind.GlPosition => GlPosition,
        RefKind.FragCoord => FragCoord,
        RefKind.VertexId => Value.Int(VertexId),
        RefKind.InstanceId => Value.Int(InstanceId),
        _ => default,
    };

    public void Store(in VarRef r, in Value v)
    {
        switch (r.Kind)
        {
            case RefKind.Local: Locals[r.Index] = v; break;
            case RefKind.Uniform: Uniforms[r.Index] = v; break;
            case RefKind.Input: Inputs[r.Index] = v; break;
            case RefKind.Output: Outputs[r.Index] = v; break;
            case RefKind.GlPosition: GlPosition = v; break;
            case RefKind.FragCoord: FragCoord = v; break;
        }
    }

    public Value SampleTexture(int unit, float u, float v)
    {
        if (TextureUnits is null || unit < 0 || unit >= TextureUnits.Length) return Value.Zero(VType.Vec4);
        return TextureUnits[unit]?.Sample(u, v) ?? Value.Zero(VType.Vec4);
    }
}

public unsafe abstract class Expr
{
    public VType Type;
    public abstract Value Eval(ExecContext c);
}

public unsafe sealed class LiteralExpr : Expr
{
    public Value Literal;
    public override Value Eval(ExecContext c) => Literal;
}

public unsafe sealed class VarExpr : Expr
{
    public VarRef Ref;
    public override Value Eval(ExecContext c) => c.Load(Ref);
}

public unsafe sealed class SwizzleExpr : Expr
{
    public Expr Receiver = null!;
    public string Components = "";
    public override Value Eval(ExecContext c) => GlslOps.Swizzle(Receiver.Eval(c), Components);
}

public unsafe sealed class AssignExpr : Expr
{
    public Expr Target = null!; // VarExpr 或 SwizzleExpr(VarExpr)
    public string Op = "=";
    public Expr Rhs = null!;

    public override Value Eval(ExecContext c)
    {
        var rhs = Rhs.Eval(c);
        if (Target is VarExpr v)
        {
            if (Op != "=")
                rhs = GlslOps.BinaryApply(Op[0], c.Load(v.Ref), rhs);
            var stored = Value.Coerce(rhs, v.Ref.Type);
            c.Store(v.Ref, stored);
            return stored;
        }

        var sw = (SwizzleExpr)Target;
        var recv = (VarExpr)sw.Receiver;
        var updated = c.Load(recv.Ref);
        if (Op != "=")
            rhs = GlslOps.BinaryApply(Op[0], GlslOps.Swizzle(updated, sw.Components), rhs);
        bool toInt = updated.IsInt;
        for (int i = 0; i < sw.Components.Length; i++)
        {
            int dst = GlslOps.SwizzleSlot(sw.Components[i]);
            float x = rhs.F[i];
            updated.F[dst] = toInt ? (int)x : x;
        }
        c.Store(recv.Ref, updated);
        return rhs;
    }
}

public unsafe sealed class BinaryExpr : Expr
{
    public string Op = "";
    public Expr L = null!, R = null!;

    public override Value Eval(ExecContext c)
    {
        var l = L.Eval(c);
        if (Op == "&&") return Value.Boolv(l.Bool && R.Eval(c).Bool);
        if (Op == "||") return Value.Boolv(l.Bool || R.Eval(c).Bool);
        var r = R.Eval(c);
        return Op switch
        {
            "+" or "-" or "/" => GlslOps.Arith(l, r, Op[0]),
            "*" => GlslOps.Mul(l, r),
            _ => GlslOps.Compare(l, r, Op),
        };
    }
}

public unsafe sealed class UnaryExpr : Expr
{
    public string Op = "";
    public Expr E = null!;
    public override Value Eval(ExecContext c)
    {
        var v = E.Eval(c);
        return Op switch
        {
            "-" => GlslOps.Negate(v),
            "!" => Value.Boolv(!v.Bool),
            _ => v,
        };
    }
}

/// <summary>类型构造调用：vec3(...) / mat4(...) / float(...) ...</summary>
public unsafe sealed class ConstructExpr : Expr
{
    public VType Target;
    public Expr[] Args = [];
    public override Value Eval(ExecContext c)
    {
        Span<Value> vals = stackalloc Value[Args.Length];
        for (int i = 0; i < Args.Length; i++) vals[i] = Args[i].Eval(c);
        return GlslOps.Construct(Target, vals);
    }
}

/// <summary>内建函数调用：texture() 与常用数学函数。</summary>
public unsafe sealed class BuiltinExpr : Expr
{
    public string Name = "";
    public Expr[] Args = [];
    public override Value Eval(ExecContext c)
    {
        if (Name == "texture")
        {
            var s = Args[0].Eval(c);
            var uv = Args[1].Eval(c);
            return c.SampleTexture((int)s.F[0], uv.F[0], uv.F[1]);
        }

        int n = Args.Length;
        Span<Value> a = stackalloc Value[n];
        for (int i = 0; i < n; i++) a[i] = Args[i].Eval(c);
        return GlslOps.Builtin(Name, a, this, c);
    }
}

public unsafe abstract class Stmt
{
    public abstract void Exec(ExecContext c);
}

public sealed class BlockStmt : Stmt
{
    public Stmt[] Stmts = [];
    public override void Exec(ExecContext c)
    {
        foreach (var s in Stmts)
        {
            s.Exec(c);
            if (c.Returned) return;
        }
    }
}

public sealed class DeclStmt : Stmt
{
    public int Slot;
    public VType VarType;
    public Expr? Init;
    public override void Exec(ExecContext c)
    {
        c.Locals[Slot] = Init is null ? Value.Zero(VarType) : Value.Coerce(Init.Eval(c), VarType);
    }
}

public sealed class ExprStmt : Stmt
{
    public Expr E = null!;
    public override void Exec(ExecContext c) => E.Eval(c);
}

public sealed class IfStmt : Stmt
{
    public Expr Cond = null!;
    public Stmt Then = null!;
    public Stmt? Else;
    public override void Exec(ExecContext c)
    {
        if (Cond.Eval(c).Bool) Then.Exec(c);
        else Else?.Exec(c);
    }
}

public sealed class ReturnStmt : Stmt
{
    public override void Exec(ExecContext c) => c.Returned = true;
}
