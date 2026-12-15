// SPDX-License-Identifier: MIT
namespace FeatherRender.Glsl;

/// <summary>
/// GLSL 编译器前端：把着色器源码解析成语句 / 表达式树。支持 OpenGL 3.3 core 风格 GLSL 的常用子集：
/// <c>layout(location=N) in</c>、<c>in/out/uniform</c>、<c>const</c>、标量 / 向量 / 矩阵运算、分量重排、
/// 构造器、<c>if/else</c>、<c>return</c>、<c>texture()</c> 与一批数学内建函数。
/// 暂不支持：循环、自定义函数、数组、结构体、预处理宏（遇到会明确报错并写进 info log）。
/// </summary>
public sealed class Parser
{
    private readonly List<Token> _t;
    private readonly bool _vertex;
    private readonly CompiledShader _s = new();
    private int _i;
    private int _localCount;

    private readonly List<Dictionary<string, VarRef>> _scopes = new();
    private readonly Dictionary<string, Value> _consts = new();
    private readonly Dictionary<int, (VType Type, string Name)> _inputs = new();

    private Parser(List<Token> tokens, bool vertex)
    {
        _t = tokens;
        _vertex = vertex;
        _s.IsVertex = vertex;
        _scopes.Add(new Dictionary<string, VarRef>());
    }

    public static CompiledShader Compile(string source, bool vertex)
    {
        var parser = new Parser(Lexer.Tokenize(source), vertex);
        return parser.ParseUnit();
    }

    // ------------------------------------------------------------ 基础

    private Token Cur => _t[_i];
    private Token Peek(int n = 1) => _i + n < _t.Count ? _t[_i + n] : _t[^1];
    private Token Next() => _t[_i++];

    private bool IsPunct(string p) => Cur.Kind == TokenKind.Punct && Cur.Text == p;
    private bool IsIdent(string s) => Cur.Kind == TokenKind.Ident && Cur.Text == s;

    private void Expect(string punct)
    {
        if (!IsPunct(punct))
            throw new GlslException(Cur.Line, $"期望 '{punct}'，实际是 '{Cur.Text}'");
        _i++;
    }

    private string ExpectIdent()
    {
        if (Cur.Kind != TokenKind.Ident)
            throw new GlslException(Cur.Line, $"期望标识符，实际是 '{Cur.Text}'");
        return Next().Text;
    }

    private static VType? TryType(string name) => name switch
    {
        "float" => VType.Float, "vec2" => VType.Vec2, "vec3" => VType.Vec3, "vec4" => VType.Vec4,
        "int" => VType.Int, "ivec2" => VType.IVec2, "ivec3" => VType.IVec3, "ivec4" => VType.IVec4,
        "bool" => VType.Bool, "mat2" => VType.Mat2, "mat3" => VType.Mat3, "mat4" => VType.Mat4,
        "sampler2D" => VType.Sampler2D,
        "void" => VType.Void,
        _ => null,
    };

    private VType ParseType()
    {
        if (Cur.Kind != TokenKind.Ident) throw new GlslException(Cur.Line, $"期望类型名，实际是 '{Cur.Text}'");
        var t = TryType(Cur.Text) ?? throw new GlslException(Cur.Line, $"未知类型 '{Cur.Text}'");
        _i++;
        return t;
    }

    private void PushScope() => _scopes.Add(new Dictionary<string, VarRef>());
    private void PopScope() => _scopes.RemoveAt(_scopes.Count - 1);

    private void DeclareGlobal(string name, RefKind kind, int index, VType type)
        => _scopes[0][name] = new VarRef(kind, index, type);

    // ------------------------------------------------------------ 顶层

    private CompiledShader ParseUnit()
    {
        int layoutLocation = -1;
        while (Cur.Kind != TokenKind.End)
        {
            if (IsPunct(";")) { _i++; continue; }

            if (IsIdent("precision"))
            {
                while (!IsPunct(";") && Cur.Kind != TokenKind.End) _i++;
                if (IsPunct(";")) _i++;
                continue;
            }

            if (IsIdent("layout"))
            {
                layoutLocation = ParseLayout();
                continue;
            }

            if (IsIdent("const"))
            {
                _i++;
                var ct = ParseType();
                string cname = ExpectIdent();
                Expect("=");
                var lit = ParseAssignment();
                Expect(";");
                var value = lit.Eval(new ExecContext());
                _consts[cname] = value.Type == ct ? value : Value.Coerce(value, ct);
                layoutLocation = -1;
                continue;
            }

            if (IsIdent("uniform"))
            {
                _i++;
                var ut = ParseType();
                string uname = ExpectIdent();
                if (IsPunct("[")) throw new GlslException(Cur.Line, "uniform 数组暂不支持");
                Expect(";");
                int uIdx = _s.UniformTypes.Length;
                Array.Resize(ref _s.UniformTypes, uIdx + 1);
                Array.Resize(ref _s.UniformNames, uIdx + 1);
                _s.UniformTypes[uIdx] = ut;
                _s.UniformNames[uIdx] = uname;
                DeclareGlobal(uname, RefKind.Uniform, uIdx, ut);
                layoutLocation = -1;
                continue;
            }

            if (IsIdent("in") || IsIdent("out"))
            {
                bool isIn = IsIdent("in");
                _i++;
                var vt = ParseType();
                string vname = ExpectIdent();
                Expect(";");
                DeclareInterface(isIn, vt, vname, layoutLocation);
                layoutLocation = -1;
                continue;
            }

            // 函数定义（只支持 void main）
            if (Cur.Kind == TokenKind.Ident && TryType(Cur.Text) is { } retType)
            {
                _i++;
                string fname = ExpectIdent();
                if (fname != "main")
                    throw new GlslException(Cur.Line, $"暂不支持自定义函数 '{fname}'（只支持 main）");
                if (retType != VType.Void)
                    throw new GlslException(Cur.Line, "main 必须返回 void");
                Expect("(");
                if (!IsPunct(")"))
                {
                    if (IsIdent("void")) _i++;
                    else throw new GlslException(Cur.Line, "main 不能带参数");
                }
                Expect(")");
                if (_s.Main is not null) throw new GlslException(Cur.Line, "重复定义 main");
                _s.Main = (BlockStmt)ParseBlock();
                continue;
            }

            throw new GlslException(Cur.Line, $"无法解析的顶层声明，起始于 '{Cur.Text}'");
        }

        if (_s.Main is null) throw new GlslException(1, "着色器缺少 void main()");

        // 收尾：把接口变量整理成定长数组
        if (_vertex)
        {
            int maxLoc = -1;
            foreach (var kv in _inputs) maxLoc = Math.Max(maxLoc, kv.Key);
            _s.InputTypes = new VType[maxLoc + 1];
            _s.InputNames = new string[maxLoc + 1];
            for (int k = 0; k <= maxLoc; k++)
            {
                if (_inputs.TryGetValue(k, out var info))
                {
                    _s.InputTypes[k] = info.Type;
                    _s.InputNames[k] = info.Name;
                    _s.AttributeLocations[info.Name] = k;
                }
                else
                {
                    _s.InputTypes[k] = VType.Void;
                    _s.InputNames[k] = "";
                }
            }
        }
        else
        {
            int n = _inputs.Count == 0 ? 0 : _inputs.Keys.Max() + 1;
            _s.InputTypes = new VType[n];
            _s.InputNames = new string[n];
            for (int k = 0; k < n; k++)
            {
                if (_inputs.TryGetValue(k, out var info)) { _s.InputTypes[k] = info.Type; _s.InputNames[k] = info.Name; }
                else { _s.InputTypes[k] = VType.Void; _s.InputNames[k] = ""; }
            }
        }
        _s.LocalCount = _localCount;
        return _s;
    }

    private int ParseLayout()
    {
        _i++; // layout
        Expect("(");
        int location = -1;
        while (!IsPunct(")"))
        {
            string key = ExpectIdent();
            if (IsPunct("="))
            {
                _i++;
                if (Cur.Kind != TokenKind.IntLit) throw new GlslException(Cur.Line, "layout 的值必须是整数字面量");
                int v = Next().IntValue;
                if (key == "location") location = v;
            }
            if (IsPunct(",")) _i++;
            else if (!IsPunct(")")) throw new GlslException(Cur.Line, "layout 列表格式错误");
        }
        Expect(")");
        return location;
    }

    private void DeclareInterface(bool isIn, VType type, string name, int layoutLocation)
    {
        if (_vertex)
        {
            if (isIn)
            {
                int loc = layoutLocation;
                if (loc < 0)
                {
                    loc = 0;
                    while (_inputs.ContainsKey(loc)) loc++;
                }
                if (_inputs.ContainsKey(loc)) throw new GlslException(Cur.Line, $"属性位置 {loc} 重复");
                _inputs[loc] = (type, name);
                // 占位注册，最终 location 在收尾阶段确定
                _scopes[0][name] = new VarRef(RefKind.Input, loc, type);
            }
            else
            {
                int idx = _s.OutputTypes.Length;
                Array.Resize(ref _s.OutputTypes, idx + 1);
                Array.Resize(ref _s.OutputNames, idx + 1);
                _s.OutputTypes[idx] = type;
                _s.OutputNames[idx] = name;
                DeclareGlobal(name, RefKind.Output, idx, type);
            }
        }
        else
        {
            if (isIn)
            {
                int idx = _inputs.Count == 0 ? 0 : _inputs.Keys.Max() + 1;
                _inputs[idx] = (type, name);
                DeclareGlobal(name, RefKind.Input, idx, type);
            }
            else
            {
                int idx = _s.OutputTypes.Length;
                if (idx > 0) throw new GlslException(Cur.Line, "片元着色器暂只支持一个 out 颜色输出");
                Array.Resize(ref _s.OutputTypes, 1);
                Array.Resize(ref _s.OutputNames, 1);
                _s.OutputTypes[0] = type;
                _s.OutputNames[0] = name;
                DeclareGlobal(name, RefKind.Output, 0, type);
            }
        }
    }

    // ------------------------------------------------------------ 语句

    private BlockStmt ParseBlock()
    {
        Expect("{");
        PushScope();
        var list = new List<Stmt>();
        while (!IsPunct("}"))
        {
            if (Cur.Kind == TokenKind.End) throw new GlslException(Cur.Line, "代码块缺少 '}'");
            list.Add(ParseStatement());
        }
        Expect("}");
        PopScope();
        return new BlockStmt { Stmts = list.ToArray() };
    }

    private Stmt ParseStatement()
    {
        if (IsPunct("{")) return ParseBlock();
        if (IsPunct(";")) { _i++; return new BlockStmt(); }

        if (IsIdent("if"))
        {
            _i++;
            Expect("(");
            var cond = ParseAssignment();
            if (cond.Type != VType.Bool) cond = WrapBool(cond);
            Expect(")");
            var then = ParseStatement();
            Stmt? els = null;
            if (IsIdent("else")) { _i++; els = ParseStatement(); }
            return new IfStmt { Cond = cond, Then = then, Else = els };
        }

        if (IsIdent("return"))
        {
            _i++;
            if (!IsPunct(";")) throw new GlslException(Cur.Line, "main 里的 return 不能带返回值");
            Expect(";");
            return new ReturnStmt();
        }

        if (IsIdent("while") || IsIdent("for") || IsIdent("do") || IsIdent("switch"))
            throw new GlslException(Cur.Line, $"暂不支持 '{Cur.Text}' 语句");

        if (IsIdent("discard"))
            throw new GlslException(Cur.Line, "暂不支持 discard");

        // 局部声明：以类型关键字开头（可带 const）
        int save = _i;
        if (IsIdent("const")) _i++;
        if (Cur.Kind == TokenKind.Ident && TryType(Cur.Text) is { } vt && Peek().Kind == TokenKind.Ident)
        {
            _i++;
            string name = ExpectIdent();
            Expr? init = null;
            if (IsPunct("=")) { _i++; init = ParseAssignment(); }
            Expect(";");
            int slot = _localCount++;
            _scopes[^1][name] = new VarRef(RefKind.Local, slot, vt);
            if (init is not null) init.Type = vt;
            return new DeclStmt { Slot = slot, VarType = vt, Init = init };
        }
        _i = save;

        var e = ParseAssignment();
        Expect(";");
        return new ExprStmt { E = e };
    }

    private static Expr WrapBool(Expr e)
    {
        // 允许 if (intExpr) 这种写法：按 != 0 处理
        e.Type = VType.Bool;
        return e;
    }

    // ------------------------------------------------------------ 表达式

    private Expr ParseAssignment()
    {
        var left = ParseOr();
        if (Cur.Kind == TokenKind.Punct && Cur.Text is "=" or "+=" or "-=" or "*=" or "/=")
        {
            string op = Next().Text;
            int line = Cur.Line;
            var right = ParseAssignment();
            if (left is not VarExpr && !(left is SwizzleExpr { Receiver: VarExpr }))
                throw new GlslException(line, "赋值左侧必须是变量或分量");
            left.Type = left.Type == VType.Void ? right.Type : left.Type;
            return new AssignExpr { Target = left, Op = op, Rhs = right, Type = left.Type };
        }
        return left;
    }

    private Expr ParseOr()
    {
        var l = ParseAnd();
        while (IsPunct("||")) { _i++; var r = ParseAnd(); l = Binary("||", l, r, VType.Bool); }
        return l;
    }

    private Expr ParseAnd()
    {
        var l = ParseEquality();
        while (IsPunct("&&")) { _i++; var r = ParseEquality(); l = Binary("&&", l, r, VType.Bool); }
        return l;
    }

    private Expr ParseEquality()
    {
        var l = ParseRelational();
        while (Cur.Kind == TokenKind.Punct && Cur.Text is "==" or "!=")
        {
            string op = Next().Text;
            var r = ParseRelational();
            l = Binary(op, l, r, VType.Bool);
        }
        return l;
    }

    private Expr ParseRelational()
    {
        var l = ParseAdditive();
        while (Cur.Kind == TokenKind.Punct && Cur.Text is "<" or ">" or "<=" or ">=")
        {
            string op = Next().Text;
            var r = ParseAdditive();
            l = Binary(op, l, r, VType.Bool);
        }
        return l;
    }

    private Expr ParseAdditive()
    {
        var l = ParseMultiplicative();
        while (Cur.Kind == TokenKind.Punct && Cur.Text is "+" or "-")
        {
            string op = Next().Text;
            var r = ParseMultiplicative();
            l = Binary(op, l, r, GlslOps.BinaryResult(l.Type, r.Type));
        }
        return l;
    }

    private Expr ParseMultiplicative()
    {
        var l = ParseUnary();
        while (Cur.Kind == TokenKind.Punct && Cur.Text is "*" or "/")
        {
            string op = Next().Text;
            var r = ParseUnary();
            VType rt;
            if (op == "*")
            {
                if (l.Type.IsMatrix() && r.Type.IsMatrix()) rt = l.Type;
                else if (l.Type.IsMatrix() && r.Type.IsVector()) rt = r.Type;
                else if (l.Type.IsVector() && r.Type.IsMatrix()) rt = l.Type;
                else if (l.Type.IsMatrix() || r.Type.IsMatrix()) rt = l.Type.IsMatrix() ? l.Type : r.Type;
                else rt = GlslOps.BinaryResult(l.Type, r.Type);
            }
            else rt = GlslOps.BinaryResult(l.Type, r.Type);
            l = Binary(op, l, r, rt);
        }
        return l;
    }

    private static Expr Binary(string op, Expr l, Expr r, VType type) => new BinaryExpr { Op = op, L = l, R = r, Type = type };

    private Expr ParseUnary()
    {
        if (Cur.Kind == TokenKind.Punct && Cur.Text is "-" or "+" or "!")
        {
            string op = Next().Text;
            int line = Cur.Line;
            var e = ParseUnary();
            if (op == "!") return new UnaryExpr { Op = op, E = e, Type = VType.Bool };
            if (e.Type.IsMatrix() || e.Type.IsVector() || e.Type is VType.Float or VType.Int)
                return new UnaryExpr { Op = op, E = e, Type = e.Type };
            throw new GlslException(line, $"运算符 '{op}' 不能用于 {e.Type}");
        }
        if (Cur.Kind == TokenKind.Punct && Cur.Text is "++" or "--")
            throw new GlslException(Cur.Line, "暂不支持 ++ / --");
        return ParsePostfix();
    }

    private Expr ParsePostfix()
    {
        var e = ParsePrimary();
        while (IsPunct("."))
        {
            _i++;
            string sw = ExpectIdent();
            if (sw.Length is < 1 or > 4) throw new GlslException(Cur.Line, $"分量重排长度非法：{sw}");
            foreach (char ch in sw)
                if (GlslOps.SwizzleSlot(ch) < 0) throw new GlslException(Cur.Line, $"非法分量名 '{ch}'");
            if (!e.Type.IsVector() && !(e.Type == VType.Float && sw.Length == 1))
                throw new GlslException(Cur.Line, $"类型 {e.Type} 没有分量可重排");
            VType baseT = GlslOps.IsIntType(e.Type) ? VType.Int : VType.Float;
            VType rt = sw.Length == 1 ? baseT : Value.VectorOf(baseT, sw.Length);
            e = new SwizzleExpr { Receiver = e, Components = sw, Type = rt };
        }
        if (IsPunct("[")) throw new GlslException(Cur.Line, "暂不支持下标访问（数组 / 向量索引）");
        return e;
    }

    private Expr ParsePrimary()
    {
        var tok = Cur;
        if (tok.Kind == TokenKind.IntLit)
        {
            _i++;
            return new LiteralExpr { Literal = Value.Int(tok.IntValue), Type = VType.Int };
        }
        if (tok.Kind == TokenKind.FloatLit)
        {
            _i++;
            return new LiteralExpr { Literal = Value.Float(tok.FloatValue), Type = VType.Float };
        }
        if (IsPunct("("))
        {
            _i++;
            var e = ParseAssignment();
            Expect(")");
            return e;
        }
        if (tok.Kind != TokenKind.Ident)
            throw new GlslException(tok.Line, $"意外的符号 '{tok.Text}'");

        _i++;
        string name = tok.Text;

        if (name is "true" or "false")
            return new LiteralExpr { Literal = Value.Boolv(name == "true"), Type = VType.Bool };

        if (IsPunct("("))
        {
            _i++;
            var args = new List<Expr>();
            if (!IsPunct(")"))
            {
                while (true)
                {
                    args.Add(ParseAssignment());
                    if (IsPunct(",")) { _i++; continue; }
                    break;
                }
            }
            Expect(")");
            var argArr = args.ToArray();

            if (TryType(name) is { } ct)
            {
                if (ct is VType.Sampler2D or VType.Void) throw new GlslException(tok.Line, $"不能构造 {name}");
                return new ConstructExpr { Target = ct, Args = argArr, Type = ct };
            }

            return MakeBuiltin(tok.Line, name, argArr);
        }

        if (_consts.TryGetValue(name, out var cv))
            return new LiteralExpr { Literal = cv, Type = cv.Type };

        switch (name)
        {
            case "gl_Position":
                if (!_vertex) throw new GlslException(tok.Line, "gl_Position 只能在顶点着色器中写入");
                return new VarExpr { Ref = new VarRef(RefKind.GlPosition, 0, VType.Vec4), Type = VType.Vec4 };
            case "gl_FragCoord":
                if (_vertex) throw new GlslException(tok.Line, "gl_FragCoord 只能在片元着色器中使用");
                return new VarExpr { Ref = new VarRef(RefKind.FragCoord, 0, VType.Vec4), Type = VType.Vec4 };
            case "gl_VertexID":
                if (!_vertex) throw new GlslException(tok.Line, "gl_VertexID 只能在顶点着色器中使用");
                return new VarExpr { Ref = new VarRef(RefKind.VertexId, 0, VType.Int), Type = VType.Int };
            case "gl_InstanceID":
                if (!_vertex) throw new GlslException(tok.Line, "gl_InstanceID 只能在顶点着色器中使用");
                return new VarExpr { Ref = new VarRef(RefKind.InstanceId, 0, VType.Int), Type = VType.Int };
        }

        for (int s = _scopes.Count - 1; s >= 0; s--)
        {
            if (_scopes[s].TryGetValue(name, out var vref))
                return new VarExpr { Ref = vref, Type = vref.Type };
        }

        throw new GlslException(tok.Line, $"未声明的标识符 '{name}'");
    }

    private static Expr MakeBuiltin(int line, string name, Expr[] args)
    {
        VType rt;
        int arity;
        switch (name)
        {
            case "texture": arity = 2; rt = VType.Vec4; break;
            case "dot": arity = 2; rt = VType.Float; break;
            case "length": arity = 1; rt = VType.Float; break;
            case "normalize": arity = 1; rt = args.Length > 0 ? args[0].Type : VType.Vec3; break;
            case "abs" or "floor" or "fract" or "sin" or "cos" or "sqrt":
                arity = 1; rt = args.Length > 0 ? args[0].Type : VType.Float; break;
            case "min" or "max" or "pow" or "mix":
                arity = name == "mix" ? 3 : 2;
                rt = args.Length >= 2 ? GlslOps.BinaryResult(args[0].Type, args[1].Type) : VType.Float; break;
            case "clamp": arity = 3; rt = args.Length > 0 ? args[0].Type : VType.Float; break;
            default: throw new GlslException(line, $"未知函数 '{name}'");
        }
        if (args.Length != arity)
            throw new GlslException(line, $"函数 '{name}' 需要 {arity} 个参数，实际 {args.Length} 个");
        return new BuiltinExpr { Name = name, Args = args, Type = rt };
    }
}

internal static class VTypeExt
{
    public static bool IsMatrix(this VType t) => t is VType.Mat2 or VType.Mat3 or VType.Mat4;
    public static bool IsVector(this VType t) => t is VType.Vec2 or VType.Vec3 or VType.Vec4 or VType.IVec2 or VType.IVec3 or VType.IVec4;
}
