// SPDX-License-Identifier: MIT
using static FeatherRender.GL;

namespace FeatherRender.Glsl;

public enum RefKind : byte
{
    Local, Uniform, Input, Output, GlPosition, FragCoord, VertexId, InstanceId,
    /// <summary>非 const 全局变量（跨函数调用存在，每次着色器调用开始时重置）。</summary>
    Global,
    /// <summary>函数局部数组变量：Index 指向 ArrayFrameBase + Index 的数组槽。</summary>
    LocalArray,
    /// <summary>全局数组变量：Index 指向 GlobalArrays。</summary>
    GlobalArray,
    /// <summary>编译期常量数组：元素直接存在 IndexExpr.ConstArray 里。</summary>
    ConstArray,
}

public readonly struct VarRef
{
    public readonly RefKind Kind;
    public readonly int Index;
    public readonly VType Type; // 对数组变量而言是元素类型
    public VarRef(RefKind kind, int index, VType type) { Kind = kind; Index = index; Type = type; }
}

/// <summary>一个编译好的 GLSL 函数（含 main）。</summary>
public sealed class Function
{
    public string Name = "";
    public VType ReturnType;
    public VType[] ParamTypes = [];
    public int LocalCount;
    public int LocalArrayCount;
    public BlockStmt Body = null!;
}

/// <summary>uniform block 的 std140 布局：成员按扁平 uniform 下标记录，供 UBO 上传后回填。</summary>
public sealed class UniformBlockDesc
{
    public string Name = "";
    public int[] MemberUniformIndices = [];
    public int[] MemberOffsets = [];
    public int[] MemberSizes = [];
    public int Size;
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
    public UniformBlockDesc[] UniformBlocks = [];
    /// <summary>顶点输入名 → 属性 location（仅顶点着色器有效）。</summary>
    public Dictionary<string, int> AttributeLocations = new();
    public BlockStmt Main = null!;
    public int LocalCount;
    public int LocalArrayCount;
    public int GlobalCount;
    public int[] GlobalArrayLengths = [];
    public VType[] GlobalArrayElementTypes = [];
    public Stmt[] GlobalInits = [];
    public Function[] Functions = [];
}

/// <summary>一次着色器调用的执行上下文（复用，不随顶点 / 像素重新分配）。</summary>
public sealed unsafe class ExecContext
{
    public Value[] Locals = [];
    public Value[][] LocalArrays = [];
    public Value[] Globals = [];
    public Value[][] GlobalArrays = [];
    public Value[] Uniforms = [];
    public Value[] Inputs = [];
    public Value[] Outputs = [];
    internal TextureObject[]? TextureUnits;
    public Value GlPosition;
    public Value FragCoord;
    public int VertexId;
    public int InstanceId;
    public bool Returned;
    public bool Discarded;
    public bool Break;
    public bool Continue;
    public Value ReturnValue;
    public int FrameBase;
    public int FrameSize;
    public int ArrayFrameBase;
    public int ArrayFrameSize;
    public int CallDepth;
    public int Steps;

    public void ClearLocals() => Array.Clear(Locals, 0, Locals.Length);

    /// <summary>开始一次着色器调用：重置局部变量、全局变量（含初始值）与各类标志。</summary>
    public void PrepareInvocation(CompiledShader s)
    {
        int lc = Math.Max(1, s.LocalCount);
        if (Locals.Length < lc) Locals = new Value[lc];
        else ClearLocals();
        int lac = Math.Max(1, s.LocalArrayCount);
        if (LocalArrays.Length < lac) LocalArrays = new Value[lac][];
        FrameBase = 0;
        FrameSize = lc;
        ArrayFrameBase = 0;
        ArrayFrameSize = lac;
        CallDepth = 0;
        Returned = false;
        Discarded = false;
        Break = false;
        Continue = false;
        Steps = 0;
        ReturnValue = default;

        if (s.GlobalCount > 0)
        {
            if (Globals.Length < s.GlobalCount) Globals = new Value[s.GlobalCount];
            Array.Clear(Globals, 0, s.GlobalCount);
        }
        if (s.GlobalArrayLengths.Length > 0)
        {
            if (GlobalArrays.Length < s.GlobalArrayLengths.Length) GlobalArrays = new Value[s.GlobalArrayLengths.Length][];
            for (int i = 0; i < s.GlobalArrayLengths.Length; i++)
            {
                int len = s.GlobalArrayLengths[i];
                var arr = GlobalArrays[i];
                if (arr is null || arr.Length != len) arr = GlobalArrays[i] = new Value[len];
                var et = s.GlobalArrayElementTypes[i];
                for (int k = 0; k < len; k++) arr[k] = Value.Zero(et);
            }
        }
        for (int i = 0; i < s.GlobalInits.Length; i++) s.GlobalInits[i].Exec(this);
        Returned = false;
        Discarded = false;
        Break = false;
        Continue = false;
    }

    public Value Load(in VarRef r) => r.Kind switch
    {
        RefKind.Local => Locals[FrameBase + r.Index],
        RefKind.Global => Globals[r.Index],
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
            case RefKind.Local: Locals[FrameBase + r.Index] = v; break;
            case RefKind.Global: Globals[r.Index] = v; break;
            case RefKind.Uniform: Uniforms[r.Index] = v; break;
            case RefKind.Input: Inputs[r.Index] = v; break;
            case RefKind.Output: Outputs[r.Index] = v; break;
            case RefKind.GlPosition: GlPosition = v; break;
            case RefKind.FragCoord: FragCoord = v; break;
        }
    }

    public Value[] GetArray(in VarRef r) => r.Kind switch
    {
        RefKind.LocalArray => LocalArrays[ArrayFrameBase + r.Index] ?? [],
        RefKind.GlobalArray => GlobalArrays[r.Index] ?? [],
        _ => [],
    };

    /// <summary>调用一个用户定义函数：压入新栈帧、拷贝实参、执行函数体并恢复调用者帧。</summary>
    public Value Call(Function fn, ReadOnlySpan<Value> args)
    {
        if (++CallDepth > 64) throw new InvalidOperationException("GLSL 函数调用递归过深（>64 层）");
        int newBase = FrameBase + FrameSize;
        int newSize = Math.Max(1, fn.LocalCount);
        if (Locals.Length < newBase + newSize) Array.Resize(ref Locals, newBase + newSize);
        int newArrBase = ArrayFrameBase + ArrayFrameSize;
        int newArrSize = Math.Max(1, fn.LocalArrayCount);
        if (LocalArrays.Length < newArrBase + newArrSize) Array.Resize(ref LocalArrays, newArrBase + newArrSize);

        int savedBase = FrameBase, savedSize = FrameSize, savedArrBase = ArrayFrameBase, savedArrSize = ArrayFrameSize;
        bool savedRet = Returned;
        FrameBase = newBase;
        FrameSize = newSize;
        ArrayFrameBase = newArrBase;
        ArrayFrameSize = newArrSize;
        for (int i = 0; i < newSize; i++) Locals[newBase + i] = default;
        for (int i = 0; i < newArrSize; i++) LocalArrays[newArrBase + i] = null!;
        for (int i = 0; i < args.Length && i < newSize; i++) Locals[newBase + i] = args[i];
        Returned = false;
        ReturnValue = default;

        fn.Body.Exec(this);

        Value rv = ReturnValue;
        FrameBase = savedBase;
        FrameSize = savedSize;
        ArrayFrameBase = savedArrBase;
        ArrayFrameSize = savedArrSize;
        Returned = savedRet;
        CallDepth--;
        return fn.ReturnType == VType.Void ? default : Value.Coerce(rv, fn.ReturnType);
    }

    public Value SampleTexture(int unit, float u, float v)
    {
        if (TextureUnits is null || unit < 0 || unit >= TextureUnits.Length) return Value.Zero(VType.Vec4);
        return TextureUnits[unit]?.Sample(u, v) ?? Value.Zero(VType.Vec4);
    }

    public Value SampleTextureProj(int unit, in Value coord)
    {
        if (TextureUnits is null || unit < 0 || unit >= TextureUnits.Length) return Value.Zero(VType.Vec4);
        float w = coord.Count >= 3 ? coord.F[coord.Count - 1] : 1f;
        if (w == 0f) return Value.Zero(VType.Vec4);
        return TextureUnits[unit]?.Sample(coord.F[0] / w, coord.F[1] / w) ?? Value.Zero(VType.Vec4);
    }

    public Value FetchTexture(int unit, int x, int y)
    {
        if (TextureUnits is null || unit < 0 || unit >= TextureUnits.Length) return Value.Zero(VType.Vec4);
        return TextureUnits[unit]?.Fetch(x, y) ?? Value.Zero(VType.Vec4);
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
    public Expr Target = null!; // VarExpr、SwizzleExpr 或数组元素 IndexExpr
    public string Op = "=";
    public Expr Rhs = null!;

    public override Value Eval(ExecContext c)
    {
        var rhs = Rhs.Eval(c);
        return Write(Target, rhs, Op, c);
    }

    /// <summary>读取左值（变量 / 分量 / 数组元素）的当前值。</summary>
    public static Value Read(Expr target, ExecContext c)
    {
        if (target is VarExpr v) return c.Load(v.Ref);
        if (target is IndexExpr { IsArrayVar: true } ix)
        {
            var arr = c.GetArray(ix.ArrayRef);
            if (arr.Length == 0) return default;
            int i = Math.Clamp(ix.Index.Eval(c).IntAt(0), 0, arr.Length - 1);
            return arr[i];
        }
        return target.Eval(c);
    }

    /// <summary>把 rhs 写入左值（支持复合赋值），返回写入后的值。</summary>
    public static Value Write(Expr target, Value rhs, string op, ExecContext c)
    {
        switch (target)
        {
            case VarExpr v:
                return StoreVar(v.Ref, rhs, op, c);

            case IndexExpr { IsArrayVar: true } ix:
            {
                var arr = c.GetArray(ix.ArrayRef);
                if (arr.Length == 0) return rhs;
                int i = Math.Clamp(ix.Index.Eval(c).IntAt(0), 0, arr.Length - 1);
                var old = arr[i];
                if (op != "=") rhs = GlslOps.ApplyCompound(old, rhs, op);
                var stored = Value.Coerce(rhs, ix.ArrayRef.Type);
                arr[i] = stored;
                return stored;
            }

            case SwizzleExpr sw:
            {
                Value cur;
                VarRef rv = default;
                Value[]? arr = null;
                int arrIdx = 0;
                if (sw.Receiver is VarExpr sv) { rv = sv.Ref; cur = c.Load(rv); }
                else if (sw.Receiver is IndexExpr { IsArrayVar: true } six)
                {
                    arr = c.GetArray(six.ArrayRef);
                    if (arr.Length == 0) return rhs;
                    arrIdx = Math.Clamp(six.Index.Eval(c).IntAt(0), 0, arr.Length - 1);
                    cur = arr[arrIdx];
                }
                else
                {
                    var tmp = sw.Receiver.Eval(c);
                    var swv0 = GlslOps.Swizzle(tmp, sw.Components);
                    if (op != "=") rhs = GlslOps.ApplyCompound(swv0, rhs, op);
                    return Value.Coerce(rhs, sw.Type);
                }

                var oldSw = GlslOps.Swizzle(cur, sw.Components);
                if (op != "=") rhs = GlslOps.ApplyCompound(oldSw, rhs, op);
                bool toInt = cur.IsInt;
                for (int k = 0; k < sw.Components.Length; k++)
                {
                    int dst = GlslOps.SwizzleSlot(sw.Components[k]);
                    float x = rhs.F[k];
                    cur.F[dst] = toInt ? (int)x : x;
                }
                if (arr is not null) arr[arrIdx] = cur;
                else c.Store(rv, cur);
                return rhs;
            }
        }
        throw new InvalidOperationException("赋值目标不是可写左值");
    }

    private static Value StoreVar(in VarRef r, Value rhs, string op, ExecContext c)
    {
        var old = c.Load(r);
        if (op != "=") rhs = GlslOps.ApplyCompound(old, rhs, op);
        var stored = Value.Coerce(rhs, r.Type);
        c.Store(r, stored);
        return stored;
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
            "+" or "-" or "/" or "%" => GlslOps.Arith(l, r, Op[0]),
            "*" => GlslOps.Mul(l, r),
            "&" or "|" or "^" or "<<" or ">>" => GlslOps.BitOp(l, r, Op),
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
            "~" => GlslOps.BitNot(v),
            _ => v,
        };
    }
}

/// <summary>前置 / 后置自增自减。</summary>
public unsafe sealed class UpdateExpr : Expr
{
    public Expr Target = null!;
    public bool Increment;
    public bool Post;

    public override Value Eval(ExecContext c)
    {
        var old = AssignExpr.Read(Target, c);
        AssignExpr.Write(Target, Value.Int(1), Increment ? "+=" : "-=", c);
        return Post ? old : AssignExpr.Read(Target, c);
    }
}

/// <summary>下标访问：数组元素、矩阵列、向量分量。</summary>
public unsafe sealed class IndexExpr : Expr
{
    public Expr Base = null!;
    public Expr Index = null!;
    public bool IsArrayVar;
    public VarRef ArrayRef;
    public Value[]? ConstArray;

    public override Value Eval(ExecContext c)
    {
        int i = Index.Eval(c).IntAt(0);
        if (IsArrayVar)
        {
            var arr = c.GetArray(ArrayRef);
            if (arr.Length == 0) return Value.Zero(Type);
            return arr[Math.Clamp(i, 0, arr.Length - 1)];
        }
        if (ConstArray is not null)
            return ConstArray.Length == 0 ? Value.Zero(Type) : ConstArray[Math.Clamp(i, 0, ConstArray.Length - 1)];
        var b = Base.Eval(c);
        if (b.IsMatrix)
        {
            int n = b.Width;
            i = Math.Clamp(i, 0, n - 1);
            var r = default(Value);
            r.Type = Value.VectorOf(VType.Float, n);
            for (int k = 0; k < n; k++) r.F[k] = b.F[i * n + k];
            return r;
        }
        if (b.IsVector)
        {
            i = Math.Clamp(i, 0, b.Count - 1);
            return b.IsInt ? Value.Int((int)b.F[i]) : Value.Float(b.F[i]);
        }
        return b;
    }
}

public unsafe sealed class TernaryExpr : Expr
{
    public Expr Cond = null!, Then = null!, Else = null!;
    public override Value Eval(ExecContext c) => Cond.Eval(c).Bool ? Then.Eval(c) : Else.Eval(c);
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

/// <summary>内建函数调用：texture() / texelFetch() 与常用数学函数。</summary>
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
        if (Name == "textureProj")
        {
            var s = Args[0].Eval(c);
            var coord = Args[1].Eval(c);
            return c.SampleTextureProj((int)s.F[0], coord);
        }
        if (Name == "texelFetch")
        {
            var s = Args[0].Eval(c);
            var ix = Args[1].Eval(c);
            int x = ix.Count >= 2 ? ix.IntAt(0) : ix.IntAt(0);
            int y = ix.Count >= 2 ? ix.IntAt(1) : 0;
            return c.FetchTexture((int)s.F[0], x, y);
        }

        int n = Args.Length;
        Span<Value> a = stackalloc Value[n];
        for (int i = 0; i < n; i++) a[i] = Args[i].Eval(c);
        return GlslOps.Builtin(Name, a, this, c);
    }
}

/// <summary>调用用户自定义 GLSL 函数。</summary>
public unsafe sealed class CallExpr : Expr
{
    public Function Function = null!;
    public Expr[] Args = [];
    public override Value Eval(ExecContext c)
    {
        int n = Args.Length;
        Span<Value> argv = stackalloc Value[n];
        for (int i = 0; i < n; i++) argv[i] = Value.Coerce(Args[i].Eval(c), Function.ParamTypes[i]);
        return c.Call(Function, argv);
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
            if (c.Returned || c.Discarded || c.Break || c.Continue) return;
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
        c.Locals[c.FrameBase + Slot] = Init is null ? Value.Zero(VarType) : Value.Coerce(Init.Eval(c), VarType);
    }
}

/// <summary>局部数组声明：每次执行都分配一个零初始化的新数组。</summary>
public sealed class DeclArrayStmt : Stmt
{
    public int Slot;
    public VType ElemType;
    public int Length;
    public override void Exec(ExecContext c)
    {
        var arr = new Value[Length];
        for (int i = 0; i < Length; i++) arr[i] = Value.Zero(ElemType);
        c.LocalArrays[c.ArrayFrameBase + Slot] = arr;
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

public sealed class ForStmt : Stmt
{
    public Stmt? Init;
    public Expr? Cond;
    public Expr? Step;
    public Stmt Body = null!;

    public override void Exec(ExecContext c)
    {
        Init?.Exec(c);
        while (true)
        {
            if (Cond is not null && !Cond.Eval(c).Bool) break;
            Body.Exec(c);
            if (c.Returned || c.Discarded) return;
            if (c.Break) { c.Break = false; break; }
            if (c.Continue) c.Continue = false;
            Step?.Eval(c);
            if (++c.Steps > 4_000_000) throw new InvalidOperationException("GLSL 循环迭代次数超过上限（疑似死循环）");
        }
    }
}

public sealed class WhileStmt : Stmt
{
    public Expr Cond = null!;
    public Stmt Body = null!;

    public override void Exec(ExecContext c)
    {
        while (Cond.Eval(c).Bool)
        {
            Body.Exec(c);
            if (c.Returned || c.Discarded) return;
            if (c.Break) { c.Break = false; break; }
            if (c.Continue) c.Continue = false;
            if (++c.Steps > 4_000_000) throw new InvalidOperationException("GLSL 循环迭代次数超过上限（疑似死循环）");
        }
    }
}

public sealed class DoWhileStmt : Stmt
{
    public Expr Cond = null!;
    public Stmt Body = null!;

    public override void Exec(ExecContext c)
    {
        do
        {
            Body.Exec(c);
            if (c.Returned || c.Discarded) return;
            if (c.Break) { c.Break = false; break; }
            if (c.Continue) c.Continue = false;
            if (++c.Steps > 4_000_000) throw new InvalidOperationException("GLSL 循环迭代次数超过上限（疑似死循环）");
        } while (Cond.Eval(c).Bool);
    }
}

public sealed class BreakStmt : Stmt
{
    public override void Exec(ExecContext c) => c.Break = true;
}

public sealed class ContinueStmt : Stmt
{
    public override void Exec(ExecContext c) => c.Continue = true;
}

public sealed class DiscardStmt : Stmt
{
    public override void Exec(ExecContext c) => c.Discarded = true;
}

public sealed class ReturnStmt : Stmt
{
    public Expr? Value;
    public override void Exec(ExecContext c)
    {
        if (Value is not null) c.ReturnValue = Value.Eval(c);
        c.Returned = true;
    }
}
