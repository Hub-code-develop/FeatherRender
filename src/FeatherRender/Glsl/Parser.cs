// SPDX-License-Identifier: MIT
namespace FeatherRender.Glsl;

/// <summary>
/// GLSL 编译器前端：预处理（#moj_import / #define / #ifdef…）→ 词法 → 递归下降语法分析 → 可解释执行的 AST。
/// 覆盖渲染管线常用子集：layout / in / out / uniform 块 / const 与常量数组 / 全局变量 / 自定义函数 /
/// if / for / while / do / break / continue / return / discard / 标量·向量·矩阵运算 / swizzle / 下标 /
/// 三目运算 / 位运算 / 自增自减 以及 texture / texelFetch / textureProj 与常用数学内建函数。
/// </summary>
public sealed class Parser
{
    private readonly List<Token> _t;
    private readonly bool _vertex;
    private readonly CompiledShader _s = new();
    private int _i;
    private int _localCount;
    private int _localArrayCount;
    private int _globalCount;

    private readonly List<Dictionary<string, VarRef>> _scopes = new();
    private readonly Dictionary<string, Value> _consts = new();
    private readonly List<Value[]> _constArrayList = new();
    private readonly Dictionary<string, Value[]> _constArrays = new();
    private readonly Dictionary<int, (VType Type, string Name)> _inputs = new();
    private readonly Dictionary<string, int> _outputs = new(); // 片元输出名 → 输出槽
    private readonly Dictionary<string, Dictionary<string, VarRef>> _blockInstances = new();
    private readonly Dictionary<string, int> _blockMembers = new();
    private readonly List<UniformBlockDesc> _blockDescs = new();
    private int _blockSeq;
    private readonly Dictionary<string, List<Function>> _functions = new();
    private readonly List<Function> _allFunctions = new();
    private readonly List<int> _globalArrayLengths = new();
    private readonly List<VType> _globalArrayElemTypes = new();
    private readonly List<Stmt> _globalInits = new();
    private readonly ExecContext _constCtx = new();

    private Parser(List<Token> tokens, bool vertex)
    {
        _t = tokens;
        _vertex = vertex;
        _s.IsVertex = vertex;
        _scopes.Add(new Dictionary<string, VarRef>());
    }

    public static CompiledShader Compile(string source, bool vertex, Func<string, string?>? include = null,
        IReadOnlyDictionary<string, string>? defines = null)
    {
        string pre = Preprocessor.Process(source, include, defines);
        var parser = new Parser(Lexer.Tokenize(pre), vertex);
        return parser.ParseUnit();
    }

    // ------------------------------------------------------------ 基础

    private Token Cur => _t[_i];
    private Token Peek(int n = 1) => _i + n < _t.Count ? _t[_i + n] : _t[^1];
    private Token Next() => _t[_i++];

    private bool IsPunct(string p) => Cur.Kind == TokenKind.Punct && Cur.Text == p;
    private bool IsIdent(string s) => Cur.Kind == TokenKind.Ident && Cur.Text == s;
    private bool PeekIsPunct(string p, int n = 1) => Peek(n).Kind == TokenKind.Punct && Peek(n).Text == p;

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
        "samplerCube" => VType.Sampler2D,
        "isamplerBuffer" or "samplerBuffer" => VType.Sampler2D,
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

    private Value EvalConst(Expr e)
    {
        try { return e.Eval(_constCtx); }
        catch (Exception ex) { throw new GlslException(Cur.Line, "常量表达式无法在编译期求值：" + ex.Message); }
    }

    private int EvalConstInt(Expr e)
    {
        var v = EvalConst(e);
        return v.IntAt(0);
    }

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
                ParseConstDecl();
                layoutLocation = -1;
                continue;
            }

            if (IsIdent("uniform"))
            {
                _i++;
                // layout(std140) uniform BlockName { ... }; 形式（UBO）：成员扁平成普通 uniform
                if (Cur.Kind == TokenKind.Ident && TryType(Cur.Text) is null)
                {
                    string blockName = ExpectIdent();
                    Expect("{");
                    var memberIndices = new List<int>();
                    var memberOffsets = new List<int>();
                    var memberSizes = new List<int>();
                    int blockOffset = 0;
                    while (!IsPunct("}"))
                    {
                        if (Cur.Kind == TokenKind.End) throw new GlslException(Cur.Line, $"uniform 块 '{blockName}' 缺少 '}}'");
                        if (IsPunct(";")) { _i++; continue; }
                        var mt = ParseType();
                        string mname = ExpectIdent();
                        if (IsPunct("[")) throw new GlslException(Cur.Line, $"uniform 块成员数组暂不支持：{mname}");
                        if (IsPunct(":")) { _i++; ExpectIdent(); } // layout 限定符（如 row_major）忽略
                        Expect(";");
                        RegisterUniform(mname, mt);
                        _blockMembers[mname] = _blockSeq;
                        var (align, size) = Std140Layout(mt);
                        blockOffset = AlignUp(blockOffset, align);
                        memberIndices.Add(_s.UniformNames.Length - 1);
                        memberOffsets.Add(blockOffset);
                        memberSizes.Add(size);
                        blockOffset += size;
                    }
                    Expect("}");
                    _blockDescs.Add(new UniformBlockDesc
                    {
                        Name = blockName,
                        MemberUniformIndices = memberIndices.ToArray(),
                        MemberOffsets = memberOffsets.ToArray(),
                        MemberSizes = memberSizes.ToArray(),
                        Size = AlignUp(blockOffset, 16),
                    });
                    if (Cur.Kind == TokenKind.Ident)
                    {
                        // 命名实例（如 lightmapInfo.AmbientLightFactor）：记录字段映射，成员访问时解析
                        string inst = Next().Text;
                        var members = new Dictionary<string, VarRef>();
                        for (int u = 0; u < _s.UniformNames.Length; u++)
                            if (_blockMembers.TryGetValue(_s.UniformNames[u], out int blk) && blk == _blockSeq)
                                members[_s.UniformNames[u]] = new VarRef(RefKind.Uniform, u, _s.UniformTypes[u]);
                        _blockInstances[inst] = members;
                    }
                    Expect(";");
                    _blockSeq++;
                    layoutLocation = -1;
                    continue;
                }

                var ut = ParseType();
                string uname = ExpectIdent();
                if (IsPunct("[")) throw new GlslException(Cur.Line, "uniform 数组暂不支持");
                Expect(";");
                RegisterUniform(uname, ut);
                layoutLocation = -1;
                continue;
            }

            if (IsIdent("flat") || IsIdent("smooth") || IsIdent("noperspective") || IsIdent("centroid") || IsIdent("invariant") || IsIdent("sample"))
            {
                _i++; // 插值限定符：语法接受，运行时光栅器按默认平滑插值处理
                continue;
            }

            if (IsIdent("in") || IsIdent("out"))
            {
                bool isIn = IsIdent("in");
                _i++;
                var vt = ParseType();
                string vname = ExpectIdent();
                if (IsPunct("[")) throw new GlslException(Cur.Line, $"接口数组暂不支持：{vname}");
                Expect(";");
                DeclareInterface(isIn, vt, vname, layoutLocation);
                layoutLocation = -1;
                continue;
            }

            // 函数定义 / 原型，或全局变量声明：都以类型开头
            if (Cur.Kind == TokenKind.Ident && TryType(Cur.Text) is { } retType)
            {
                if (Peek().Kind == TokenKind.Ident && PeekIsPunct("(", 2))
                {
                    _i++; // 返回类型
                    ParseFunction(retType);
                    layoutLocation = -1;
                    continue;
                }
                if (Peek().Kind == TokenKind.Ident)
                {
                    ParseGlobalVarDecl();
                    layoutLocation = -1;
                    continue;
                }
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
        _s.GlobalCount = _globalCount;
        _s.GlobalArrayLengths = _globalArrayLengths.ToArray();
        _s.GlobalArrayElementTypes = _globalArrayElemTypes.ToArray();
        _s.GlobalInits = _globalInits.ToArray();
        _s.Functions = _allFunctions.ToArray();
        _s.UniformBlocks = _blockDescs.ToArray();
        return _s;
    }

    /// <summary>std140 对齐：matC 按列存储、每列 16 字节；vec3 占 12 但对齐 16。</summary>
    private static (int Align, int Size) Std140Layout(VType t) => t switch
    {
        VType.Float or VType.Int or VType.Bool or VType.Sampler2D => (4, 4),
        VType.Vec2 or VType.IVec2 => (8, 8),
        VType.Vec3 or VType.IVec3 => (16, 12),
        VType.Vec4 or VType.IVec4 => (16, 16),
        VType.Mat2 => (16, 32),
        VType.Mat3 => (16, 48),
        VType.Mat4 => (16, 64),
        _ => (4, 4),
    };

    private static int AlignUp(int v, int a) => (v + a - 1) / a * a;

    private void RegisterUniform(string name, VType type)
    {
        int uIdx = _s.UniformTypes.Length;
        Array.Resize(ref _s.UniformTypes, uIdx + 1);
        Array.Resize(ref _s.UniformNames, uIdx + 1);
        _s.UniformTypes[uIdx] = type;
        _s.UniformNames[uIdx] = name;
        DeclareGlobal(name, RefKind.Uniform, uIdx, type);
    }

    private void ParseConstDecl()
    {
        int line = Cur.Line;
        _i++; // const
        var ct = ParseType();
        bool arrayType = false;
        if (IsPunct("["))
        {
            _i++;
            Expect("]");
            arrayType = true;
        }
        string cname = ExpectIdent();

        if (arrayType || IsPunct("["))
        {
            if (!arrayType)
            {
                // const T name[N] = ...：按带大小数组处理（这里要求初始化列表长度与 N 一致）
                _i++;
                var sizeExpr = ParseAssignment();
                Expect("]");
                int declaredLen = EvalConstInt(sizeExpr);
                Expect("=");
                var arr = ParseArrayLiteral(ct, line);
                if (arr.Length != declaredLen)
                    throw new GlslException(line, $"常量数组 '{cname}' 声明长度 {declaredLen} 与初始化元素数 {arr.Length} 不一致");
                RegisterConstArray(cname, ct, arr);
                return;
            }
            Expect("=");
            var arr2 = ParseArrayLiteral(ct, line);
            RegisterConstArray(cname, ct, arr2);
            return;
        }

        Expect("=");
        var lit = ParseAssignment();
        Expect(";");
        var value = EvalConst(lit);
        _consts[cname] = value.Type == ct ? value : Value.Coerce(value, ct);
    }

    private void RegisterConstArray(string name, VType elem, Value[] arr)
    {
        int idx = _constArrayList.Count;
        _constArrayList.Add(arr);
        _constArrays[name] = arr;
        DeclareGlobal(name, RefKind.ConstArray, idx, elem);
    }

    /// <summary>解析 <c>vec3[]( vec3(...), ... )</c> 常量数组初始化器。</summary>
    private Value[] ParseArrayLiteral(VType elem, int line)
    {
        if (!(Cur.Kind == TokenKind.Ident && TryType(Cur.Text) is not null))
            throw new GlslException(Cur.Line, "常量数组初始化器必须以 Type[](...) 形式给出");
        _i++;
        Expect("[");
        Expect("]");
        Expect("(");
        var items = new List<Value>();
        if (!IsPunct(")"))
        {
            while (true)
            {
                var e = ParseAssignment();
                var v = EvalConst(e);
                items.Add(v.Type == elem ? v : Value.Coerce(v, elem));
                if (IsPunct(",")) { _i++; continue; }
                break;
            }
        }
        Expect(")");
        return items.ToArray();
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
                int idx = layoutLocation;
                if (idx < 0)
                {
                    idx = 0;
                    while (idx < _s.OutputTypes.Length && _s.OutputTypes[idx] != VType.Void) idx++;
                }
                if (_s.OutputTypes.Length <= idx)
                {
                    int old = _s.OutputTypes.Length;
                    Array.Resize(ref _s.OutputTypes, idx + 1);
                    Array.Resize(ref _s.OutputNames, idx + 1);
                    for (int k = old; k <= idx; k++) { _s.OutputTypes[k] = VType.Void; _s.OutputNames[k] = ""; }
                }
                _s.OutputTypes[idx] = type;
                _s.OutputNames[idx] = name;
                DeclareGlobal(name, RefKind.Output, idx, type);
            }
        }
    }

    private void ParseGlobalVarDecl()
    {
        int line = Cur.Line;
        var t = ParseType();
        if (IsPunct("[")) throw new GlslException(Cur.Line, "不支持全局数组类型声明语法 'Type[] name'（常量数组请用 const）");
        string name = ExpectIdent();
        if (IsPunct("["))
        {
            _i++;
            var sizeE = ParseAssignment();
            Expect("]");
            int len = EvalConstInt(sizeE);
            if (len <= 0) throw new GlslException(line, $"数组 '{name}' 长度必须为正");
            if (IsPunct("=")) throw new GlslException(Cur.Line, "非 const 全局数组不支持初始化器");
            Expect(";");
            int slot = _globalArrayLengths.Count;
            _globalArrayLengths.Add(len);
            _globalArrayElemTypes.Add(t);
            DeclareGlobal(name, RefKind.GlobalArray, slot, t);
            return;
        }

        int gslot = _globalCount++;
        var vref = new VarRef(RefKind.Global, gslot, t);
        _scopes[0][name] = vref;
        if (IsPunct("="))
        {
            _i++;
            var init = ParseAssignment();
            _globalInits.Add(new ExprStmt
            {
                E = new AssignExpr { Target = new VarExpr { Ref = vref, Type = t }, Op = "=", Rhs = init, Type = t },
            });
        }
        Expect(";");
    }

    private void ParseFunction(VType retType)
    {
        int line = Cur.Line;
        string fname = ExpectIdent();
        Expect("(");
        var paramTypes = new List<VType>();
        var paramNames = new List<string>();
        if (!IsPunct(")"))
        {
            if (IsIdent("void")) _i++;
            else
            {
                while (true)
                {
                    var pt = ParseType();
                    string pn = ExpectIdent();
                    if (IsPunct("[")) throw new GlslException(Cur.Line, $"函数 '{fname}' 的数组参数暂不支持");
                    paramTypes.Add(pt);
                    paramNames.Add(pn);
                    if (IsPunct(",")) { _i++; continue; }
                    break;
                }
            }
        }
        Expect(")");

        if (fname == "main")
        {
            if (retType != VType.Void) throw new GlslException(line, "main 必须返回 void");
            if (paramTypes.Count != 0) throw new GlslException(line, "main 不能带参数");
            if (_s.Main is not null) throw new GlslException(line, "重复定义 main");
        }

        var fn = new Function { Name = fname, ReturnType = retType, ParamTypes = paramTypes.ToArray() };

        if (IsPunct(";"))
        {
            _i++;
            // 函数原型：登记签名，等定义时替换
            AddFunction(fn);
            return;
        }

        AddFunction(fn);
        _allFunctions.Add(fn);

        int savedLocals = _localCount, savedArrays = _localArrayCount;
        _localCount = 0;
        _localArrayCount = 0;
        PushScope();
        for (int k = 0; k < paramNames.Count; k++)
        {
            int slot = _localCount++;
            _scopes[^1][paramNames[k]] = new VarRef(RefKind.Local, slot, paramTypes[k]);
        }
        var body = ParseBlock();
        PopScope();
        fn.LocalCount = _localCount;
        fn.LocalArrayCount = _localArrayCount;
        fn.Body = body;

        if (fname == "main")
        {
            _s.Main = body;
            _s.LocalCount = fn.LocalCount;
            _s.LocalArrayCount = fn.LocalArrayCount;
        }
        _localCount = savedLocals;
        _localArrayCount = savedArrays;
    }

    private void AddFunction(Function fn)
    {
        if (!_functions.TryGetValue(fn.Name, out var list)) _functions[fn.Name] = list = new List<Function>();
        for (int k = 0; k < list.Count; k++)
        {
            if (list[k].ParamTypes.Length == fn.ParamTypes.Length && list[k].Body is null)
            {
                list[k] = fn; // 原型 → 定义
                return;
            }
        }
        list.Add(fn);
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

    /// <summary>若当前位置是局部声明则解析并返回，否则返回 null 且不消耗 token。</summary>
    private Stmt? TryParseLocalDecl(bool consumeSemicolon)
    {
        int save = _i;
        bool isConst = false;
        if (IsIdent("const")) { _i++; isConst = true; }
        if (Cur.Kind == TokenKind.Ident && TryType(Cur.Text) is { } vt && Peek().Kind == TokenKind.Ident)
        {
            _i++;
            string name = ExpectIdent();
            if (IsPunct("["))
            {
                _i++;
                var sizeExpr = ParseAssignment();
                Expect("]");
                int len = EvalConstInt(sizeExpr);
                if (len <= 0) throw new GlslException(Cur.Line, $"数组 '{name}' 长度必须为正");
                if (IsPunct("=")) throw new GlslException(Cur.Line, "局部数组不支持整体初始化器");
                if (consumeSemicolon) Expect(";");
                int aslot = _localArrayCount++;
                _scopes[^1][name] = new VarRef(RefKind.LocalArray, aslot, vt);
                return new DeclArrayStmt { Slot = aslot, ElemType = vt, Length = len };
            }
            Expr? init = null;
            if (IsPunct("=")) { _i++; init = ParseAssignment(); }
            if (consumeSemicolon) Expect(";");
            int slot = _localCount++;
            _scopes[^1][name] = new VarRef(RefKind.Local, slot, vt);
            if (init is not null && init.Type == VType.Void) init.Type = vt;
            return new DeclStmt { Slot = slot, VarType = vt, Init = init };
        }
        _i = save;
        _ = isConst;
        return null;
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
            Expect(")");
            var then = ParseStatement();
            Stmt? els = null;
            if (IsIdent("else")) { _i++; els = ParseStatement(); }
            return new IfStmt { Cond = cond, Then = then, Else = els };
        }

        if (IsIdent("return"))
        {
            _i++;
            if (IsPunct(";")) { _i++; return new ReturnStmt(); }
            var e = ParseAssignment();
            Expect(";");
            return new ReturnStmt { Value = e };
        }

        if (IsIdent("discard"))
        {
            _i++;
            Expect(";");
            return new DiscardStmt();
        }

        if (IsIdent("break"))
        {
            _i++;
            Expect(";");
            return new BreakStmt();
        }

        if (IsIdent("continue"))
        {
            _i++;
            Expect(";");
            return new ContinueStmt();
        }

        if (IsIdent("for"))
        {
            _i++;
            Expect("(");
            PushScope();
            Stmt? init = null;
            if (IsPunct(";")) _i++;
            else
            {
                init = TryParseLocalDecl(true) ?? ParseExprStatement();
            }
            Expr? cond = null;
            if (!IsPunct(";")) cond = ParseAssignment();
            Expect(";");
            Expr? step = null;
            if (!IsPunct(")")) step = ParseAssignment();
            Expect(")");
            var body = ParseStatement();
            PopScope();
            return new ForStmt { Init = init, Cond = cond, Step = step, Body = body };
        }

        if (IsIdent("while"))
        {
            _i++;
            Expect("(");
            var cond = ParseAssignment();
            Expect(")");
            var body = ParseStatement();
            return new WhileStmt { Cond = cond, Body = body };
        }

        if (IsIdent("do"))
        {
            _i++;
            var body = ParseStatement();
            if (!IsIdent("while")) throw new GlslException(Cur.Line, "do 语句缺少 while");
            _i++;
            Expect("(");
            var cond = ParseAssignment();
            Expect(")");
            Expect(";");
            return new DoWhileStmt { Cond = cond, Body = body };
        }

        if (IsIdent("switch"))
            throw new GlslException(Cur.Line, "暂不支持 'switch' 语句");

        var decl = TryParseLocalDecl(true);
        if (decl is not null) return decl;

        return ParseExprStatement();
    }

    private ExprStmt ParseExprStatement()
    {
        var e = ParseAssignment();
        Expect(";");
        return new ExprStmt { E = e };
    }

    // ------------------------------------------------------------ 表达式

    private static bool IsAssignOp(Token t) => t.Kind == TokenKind.Punct && t.Text is
        "=" or "+=" or "-=" or "*=" or "/=" or "%=" or "<<=" or ">>=" or "&=" or "|=" or "^=";

    private Expr ParseAssignment()
    {
        var left = ParseTernary();
        if (IsAssignOp(Cur))
        {
            string op = Next().Text;
            int line = Cur.Line;
            var right = ParseAssignment();
            if (!IsLValue(left))
                throw new GlslException(line, "赋值左侧必须是变量、分量或数组元素");
            if (left.Type == VType.Void) left.Type = right.Type;
            return new AssignExpr { Target = left, Op = op, Rhs = right, Type = left.Type };
        }
        return left;
    }

    private static bool IsLValue(Expr e) => e switch
    {
        VarExpr v => v.Ref.Kind is RefKind.Local or RefKind.Global or RefKind.Uniform or RefKind.Output
            or RefKind.GlPosition or RefKind.FragCoord,
        IndexExpr ix => ix.IsArrayVar,
        SwizzleExpr sw => IsLValue(sw.Receiver),
        _ => false,
    };

    private Expr ParseTernary()
    {
        var cond = ParseOr();
        if (IsPunct("?"))
        {
            _i++;
            var a = ParseAssignment();
            Expect(":");
            var b = ParseAssignment();
            return new TernaryExpr { Cond = cond, Then = a, Else = b, Type = a.Type };
        }
        return cond;
    }

    private Expr ParseOr()
    {
        var l = ParseAnd();
        while (IsPunct("||")) { _i++; var r = ParseAnd(); l = Binary("||", l, r, VType.Bool); }
        return l;
    }

    private Expr ParseAnd()
    {
        var l = ParseBitOr();
        while (IsPunct("&&")) { _i++; var r = ParseBitOr(); l = Binary("&&", l, r, VType.Bool); }
        return l;
    }

    private Expr ParseBitOr()
    {
        var l = ParseXor();
        while (IsPunct("|")) { _i++; var r = ParseXor(); l = Binary("|", l, r, l.Type); }
        return l;
    }

    private Expr ParseXor()
    {
        var l = ParseBitAnd();
        while (IsPunct("^")) { _i++; var r = ParseBitAnd(); l = Binary("^", l, r, l.Type); }
        return l;
    }

    private Expr ParseBitAnd()
    {
        var l = ParseEquality();
        while (IsPunct("&")) { _i++; var r = ParseEquality(); l = Binary("&", l, r, l.Type); }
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
        var l = ParseShift();
        while (Cur.Kind == TokenKind.Punct && Cur.Text is "<" or ">" or "<=" or ">=")
        {
            string op = Next().Text;
            var r = ParseShift();
            l = Binary(op, l, r, VType.Bool);
        }
        return l;
    }

    private Expr ParseShift()
    {
        var l = ParseAdditive();
        while (Cur.Kind == TokenKind.Punct && Cur.Text is "<<" or ">>")
        {
            string op = Next().Text;
            var r = ParseAdditive();
            l = Binary(op, l, r, l.Type);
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
        while (Cur.Kind == TokenKind.Punct && Cur.Text is "*" or "/" or "%")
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
        if (Cur.Kind == TokenKind.Punct && Cur.Text is "-" or "+" or "!" or "~")
        {
            string op = Next().Text;
            int line = Cur.Line;
            var e = ParseUnary();
            if (op == "!") return new UnaryExpr { Op = op, E = e, Type = VType.Bool };
            if (op == "~") return new UnaryExpr { Op = op, E = e, Type = e.Type };
            if (op == "+") return e;
            if (e.Type.IsMatrix() || e.Type.IsVector() || e.Type is VType.Float or VType.Int)
                return new UnaryExpr { Op = op, E = e, Type = e.Type };
            throw new GlslException(line, $"运算符 '{op}' 不能用于 {e.Type}");
        }
        if (Cur.Kind == TokenKind.Punct && Cur.Text is "++" or "--")
        {
            string op = Next().Text;
            int line = Cur.Line;
            var e = ParseUnary();
            if (!IsLValue(e)) throw new GlslException(line, $"'{op}' 只能用于变量");
            return new UpdateExpr { Target = e, Increment = op == "++", Post = false, Type = e.Type };
        }
        return ParsePostfix();
    }

    private Expr ParsePostfix()
    {
        var e = ParsePrimary();
        while (true)
        {
            if (IsPunct("."))
            {
                _i++;
                int line = Cur.Line;
                string sw = ExpectIdent();
                if (sw.Length is < 1 or > 4) throw new GlslException(line, $"分量重排长度非法：{sw}");
                foreach (char ch in sw)
                    if (GlslOps.SwizzleSlot(ch) < 0) throw new GlslException(line, $"非法分量名 '{ch}'");
                if (!e.Type.IsVector() && !(e.Type == VType.Float && sw.Length == 1))
                    throw new GlslException(line, $"类型 {e.Type} 没有分量可重排");
                VType baseT = GlslOps.IsIntType(e.Type) ? VType.Int : VType.Float;
                VType rt = sw.Length == 1 ? baseT : Value.VectorOf(baseT, sw.Length);
                e = new SwizzleExpr { Receiver = e, Components = sw, Type = rt };
            }
            else if (IsPunct("["))
            {
                _i++;
                var idx = ParseAssignment();
                Expect("]");
                e = MakeIndex(e, idx);
            }
            else if (Cur.Kind == TokenKind.Punct && Cur.Text is "++" or "--")
            {
                if (!IsLValue(e)) break;
                string op = Next().Text;
                e = new UpdateExpr { Target = e, Increment = op == "++", Post = true, Type = e.Type };
            }
            else break;
        }
        return e;
    }

    private Expr MakeIndex(Expr baseExpr, Expr idx)
    {
        if (baseExpr is VarExpr v)
        {
            if (v.Ref.Kind == RefKind.ConstArray)
                return new IndexExpr { Base = baseExpr, Index = idx, ConstArray = _constArrayList[v.Ref.Index], Type = v.Ref.Type };
            if (v.Ref.Kind is RefKind.LocalArray or RefKind.GlobalArray)
                return new IndexExpr { Base = baseExpr, Index = idx, IsArrayVar = true, ArrayRef = v.Ref, Type = v.Ref.Type };
        }
        var bt = baseExpr.Type;
        VType rt;
        if (bt.IsMatrix()) rt = Value.VectorOf(VType.Float, GlslOps.WidthOf(bt));
        else if (bt.IsVector()) rt = GlslOps.IsIntType(bt) ? VType.Int : VType.Float;
        else rt = bt;
        return new IndexExpr { Base = baseExpr, Index = idx, Type = rt };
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

        if (_blockInstances.TryGetValue(name, out var blockMembers) && IsPunct("."))
        {
            _i++;
            int fline = Cur.Line;
            string field = ExpectIdent();
            if (!blockMembers.TryGetValue(field, out var bv))
                throw new GlslException(fline, $"uniform 块 '{name}' 没有成员 '{field}'");
            return new VarExpr { Ref = bv, Type = bv.Type };
        }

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

            if (_functions.TryGetValue(name, out var overloads))
            {
                Function? match = null;
                foreach (var f in overloads)
                    if (f.ParamTypes.Length == argArr.Length) { match = f; break; }
                if (match is null)
                    throw new GlslException(tok.Line, $"函数 '{name}' 没有 {argArr.Length} 个参数的重载");
                if (match.Body is null)
                    throw new GlslException(tok.Line, $"函数 '{name}' 只有声明没有定义");
                return new CallExpr { Function = match, Args = argArr, Type = match.ReturnType };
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
        int arity2 = -1;
        VType ArgT(int i, VType fallback) => args.Length > i ? args[i].Type : fallback;
        switch (name)
        {
            case "texture": arity = 2; rt = VType.Vec4; break;
            case "textureProj": arity = 2; rt = VType.Vec4; break;
            case "texelFetch": arity = 3; arity2 = 2; rt = VType.Vec4; break;
            case "dot": arity = 2; rt = VType.Float; break;
            case "cross": arity = 2; rt = VType.Vec3; break;
            case "length": arity = 1; rt = VType.Float; break;
            case "distance": arity = 2; rt = VType.Float; break;
            case "normalize": arity = 1; rt = ArgT(0, VType.Vec3); break;
            case "abs" or "floor" or "ceil" or "trunc" or "fract" or "round" or "sign"
                or "sin" or "cos" or "tan" or "asin" or "acos" or "exp" or "log" or "exp2" or "log2"
                or "sqrt" or "inversesqrt" or "radians" or "degrees":
                arity = 1; rt = ArgT(0, VType.Float); break;
            case "atan":
                arity = 1; arity2 = 2; rt = ArgT(0, VType.Float); break;
            case "min" or "max" or "pow" or "step" or "mod":
                arity = 2; rt = args.Length >= 2 ? GlslOps.BinaryResult(args[0].Type, args[1].Type) : VType.Float; break;
            case "mix":
                arity = 3; rt = args.Length >= 2 ? GlslOps.BinaryResult(args[0].Type, args[1].Type) : VType.Float; break;
            case "clamp": arity = 3; rt = ArgT(0, VType.Float); break;
            case "smoothstep": arity = 3; rt = ArgT(2, VType.Float); break;
            case "matrixCompMult": arity = 2; rt = ArgT(0, VType.Mat4); break;
            default: throw new GlslException(line, $"未知函数 '{name}'");
        }
        if (args.Length != arity && args.Length != arity2)
            throw new GlslException(line, $"函数 '{name}' 需要 {arity} 个参数，实际 {args.Length} 个");
        return new BuiltinExpr { Name = name, Args = args, Type = rt };
    }
}

internal static class VTypeExt
{
    public static bool IsMatrix(this VType t) => t is VType.Mat2 or VType.Mat3 or VType.Mat4;
    public static bool IsVector(this VType t) => t is VType.Vec2 or VType.Vec3 or VType.Vec4 or VType.IVec2 or VType.IVec3 or VType.IVec4;
}
