// SPDX-License-Identifier: MIT
using System.Text;

namespace FeatherRender.Glsl;

/// <summary>
/// GLSL 预处理器：<c>#moj_import</c> / <c>#include</c>（通过外部回调解析）、对象式 <c>#define</c> / <c>#undef</c>、
/// <c>#ifdef / #ifndef / #if / #elif / #else / #endif</c>，以及 <c>#version / #extension / #pragma</c> 的丢弃。
/// 输出中每条输入行都保留一个换行（被丢弃的行变成空行），尽量保持行号不变。
/// </summary>
public static class Preprocessor
{
    public static string Process(string source, Func<string, string?>? include = null, IReadOnlyDictionary<string, string>? defines = null)
    {
        var macros = new Dictionary<string, string>(StringComparer.Ordinal);
        if (defines is not null)
            foreach (var kv in defines) macros[kv.Key] = kv.Value;
        return Run(source, include, macros, 0);
    }

    private static string Run(string source, Func<string, string?>? include, Dictionary<string, string> macros, int depth)
    {
        if (depth > 16) throw new GlslException(1, "#include 嵌套过深");
        var sb = new StringBuilder(source.Length + 64);
        var cond = new Stack<(bool Parent, bool Taken, bool Active)>();
        bool IsActive() => cond.Count == 0 || cond.Peek().Active;

        int lineNo = 0;
        int pos = 0;
        while (pos <= source.Length)
        {
            int nl = source.IndexOf('\n', pos);
            string line = nl < 0 ? source[pos..] : source[pos..nl];
            bool last = nl < 0;
            pos = last ? source.Length + 1 : nl + 1;
            lineNo++;

            string trimmed = line.TrimStart();
            if (trimmed.StartsWith('#'))
            {
                int p = 1;
                while (p < trimmed.Length && (char.IsLetterOrDigit(trimmed[p]) || trimmed[p] == '_')) p++;
                string dir = trimmed[1..p];
                string rest = trimmed[p..].Trim();

                if (dir == "ifdef" || dir == "ifndef")
                {
                    bool parent = IsActive();
                    string name = FirstIdent(rest);
                    bool val = macros.ContainsKey(name);
                    if (dir == "ifndef") val = !val;
                    cond.Push((parent, parent && val, parent && val));
                    sb.Append('\n');
                    continue;
                }
                if (dir == "if")
                {
                    bool parent = IsActive();
                    bool val = parent && EvalIf(ExpandMacros(rest, macros), macros, lineNo) != 0;
                    cond.Push((parent, val, val));
                    sb.Append('\n');
                    continue;
                }
                if (dir == "elif")
                {
                    if (cond.Count == 0) throw new GlslException(lineNo, "#elif 没有匹配的 #if");
                    var top = cond.Pop();
                    bool parent = top.Parent;
                    bool val = parent && !top.Taken && EvalIf(ExpandMacros(rest, macros), macros, lineNo) != 0;
                    cond.Push((parent, top.Taken || val, val));
                    sb.Append('\n');
                    continue;
                }
                if (dir == "else")
                {
                    if (cond.Count == 0) throw new GlslException(lineNo, "#else 没有匹配的 #if");
                    var top = cond.Pop();
                    cond.Push((top.Parent, true, top.Parent && !top.Taken));
                    sb.Append('\n');
                    continue;
                }
                if (dir == "endif")
                {
                    if (cond.Count == 0) throw new GlslException(lineNo, "#endif 没有匹配的 #if");
                    cond.Pop();
                    sb.Append('\n');
                    continue;
                }

                if (!IsActive()) { sb.Append('\n'); continue; }

                switch (dir)
                {
                    case "define":
                    {
                        string name = FirstIdent(rest);
                        if (name.Length == 0) throw new GlslException(lineNo, "#define 缺少宏名");
                        if (rest.Length > name.Length && rest[name.Length] == '(')
                            throw new GlslException(lineNo, $"暂不支持带参数的宏 '#define {name}(...)'");
                        string value = rest[name.Length..].Trim();
                        macros[name] = value;
                        break;
                    }
                    case "undef":
                        macros.Remove(FirstIdent(rest));
                        break;
                    case "moj_import":
                    case "include":
                    {
                        string target = ParseIncludeTarget(rest, lineNo);
                        string? body = include?.Invoke(target);
                        if (body is null) throw new GlslException(lineNo, $"找不到着色器 include '{target}'");
                        sb.Append(Run(body, include, macros, depth + 1));
                        continue;
                    }
                    case "error":
                        throw new GlslException(lineNo, "#error " + rest);
                    default:
                        // #version / #extension / #pragma / #line 等忽略
                        break;
                }
                sb.Append('\n');
                continue;
            }

            if (IsActive()) sb.Append(ExpandMacros(line, macros));
            sb.Append('\n');
            if (last) break;
        }
        if (cond.Count != 0) throw new GlslException(lineNo, "#if/#ifdef 缺少 #endif");
        return sb.ToString();
    }

    private static string FirstIdent(string s)
    {
        int i = 0;
        while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '_')) i++;
        return s[..i];
    }

    private static string ParseIncludeTarget(string rest, int lineNo)
    {
        if (rest.Length == 0) throw new GlslException(lineNo, "#moj_import 缺少路径");
        if (rest[0] == '<')
        {
            int end = rest.IndexOf('>');
            if (end < 0) throw new GlslException(lineNo, "#moj_import 的 <...> 没有闭合");
            return rest[1..end];
        }
        if (rest[0] == '"')
        {
            int end = rest.IndexOf('"', 1);
            if (end < 0) throw new GlslException(lineNo, "#moj_import 的引号没有闭合");
            return rest[1..end];
        }
        int sp = rest.IndexOfAny([' ', '\t', '/']);
        string tail = keyTail(rest);
        return tail;
        static string keyTail(string s)
        {
            // 去掉行尾 // 注释（但不破坏路径）
            int c = s.IndexOf("//", StringComparison.Ordinal);
            return (c >= 0 ? s[..c] : s).Trim();
        }
    }

    // ------------------------------------------------------------ 宏展开

    private static string ExpandMacros(string line, Dictionary<string, string> macros)
    {
        if (macros.Count == 0 || line.IndexOf('#') < 0 && !ContainsAnyMacroStart(line, macros)) return line;
        var sb = new StringBuilder(line.Length + 16);
        int i = 0;
        char prevNonSpace = '\0';
        while (i < line.Length)
        {
            char c = line[i];
            if (c == '/' && i + 1 < line.Length && line[i + 1] == '/') { sb.Append(line[i..]); break; }
            if (c == '/' && i + 1 < line.Length && line[i + 1] == '*')
            {
                int end = line.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (end < 0) { sb.Append(line[i..]); break; }
                sb.Append(line, i, end + 2 - i);
                i = end + 2;
                continue;
            }
            if (char.IsLetter(c) || c == '_')
            {
                int start = i;
                while (i < line.Length && (char.IsLetterOrDigit(line[i]) || line[i] == '_')) i++;
                string id = line[start..i];
                if (prevNonSpace != '.' && macros.TryGetValue(id, out string? val)) sb.Append(val);
                else sb.Append(id);
                prevNonSpace = id[^1];
                continue;
            }
            sb.Append(c);
            if (!char.IsWhiteSpace(c)) prevNonSpace = c;
            i++;
        }
        return sb.ToString();
    }

    private static bool ContainsAnyMacroStart(string line, Dictionary<string, string> macros)
    {
        foreach (var kv in macros)
            if (line.Contains(kv.Key, StringComparison.Ordinal)) return true;
        return false;
    }

    // ------------------------------------------------------------ #if 表达式

    private static int EvalIf(string expr, Dictionary<string, string> macros, int lineNo)
    {
        var t = new List<string>();
        for (int i = 0; i < expr.Length;)
        {
            char c = expr[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }
            if (c == '/' && i + 1 < expr.Length && expr[i + 1] == '/') break;
            if (char.IsLetter(c) || c == '_')
            {
                int s = i;
                while (i < expr.Length && (char.IsLetterOrDigit(expr[i]) || expr[i] == '_')) i++;
                string id = expr[s..i];
                if (id == "defined")
                {
                    while (i < expr.Length && char.IsWhiteSpace(expr[i])) i++;
                    bool paren = i < expr.Length && expr[i] == '(';
                    if (paren) i++;
                    while (i < expr.Length && char.IsWhiteSpace(expr[i])) i++;
                    int s2 = i;
                    while (i < expr.Length && (char.IsLetterOrDigit(expr[i]) || expr[i] == '_')) i++;
                    string name = expr[s2..i];
                    if (paren) { while (i < expr.Length && expr[i] != ')') i++; if (i < expr.Length) i++; }
                    t.Add(macros.ContainsKey(name) ? "1" : "0");
                }
                else if (macros.TryGetValue(id, out string? v) && v.Length > 0) t.Add(v);
                else t.Add("0");
                continue;
            }
            if (char.IsDigit(c)) { int s = i; while (i < expr.Length && char.IsLetterOrDigit(expr[i])) i++; t.Add(expr[s..i]); continue; }
            if (i + 1 < expr.Length && (expr.Substring(i, 2) is "&&" or "||" or "==" or "!=" or "<=" or ">=" or "<<" or ">>")) { t.Add(expr.Substring(i, 2)); i += 2; continue; }
            t.Add(c.ToString());
            i++;
        }
        int p = 0;
        int ParseOr()
        {
            int v = ParseAnd();
            while (p < t.Count && t[p] == "||") { p++; int r = ParseAnd(); v = (v != 0 || r != 0) ? 1 : 0; }
            return v;
        }
        int ParseAnd()
        {
            int v = ParseCmp();
            while (p < t.Count && t[p] == "&&") { p++; int r = ParseCmp(); v = (v != 0 && r != 0) ? 1 : 0; }
            return v;
        }
        int ParseCmp()
        {
            int v = ParseAdd();
            while (p < t.Count && t[p] is "==" or "!=" or "<" or ">" or "<=" or ">=")
            {
                string op = t[p++];
                int r = ParseAdd();
                v = op switch { "==" => v == r ? 1 : 0, "!=" => v != r ? 1 : 0, "<" => v < r ? 1 : 0, ">" => v > r ? 1 : 0, "<=" => v <= r ? 1 : 0, _ => v >= r ? 1 : 0 };
            }
            return v;
        }
        int ParseAdd()
        {
            int v = ParseMul();
            while (p < t.Count && (t[p] == "+" || t[p] == "-"))
            {
                string op = t[p++];
                int r = ParseMul();
                v = op == "+" ? v + r : v - r;
            }
            return v;
        }
        int ParseMul()
        {
            int v = ParseUnary();
            while (p < t.Count && (t[p] == "*" || t[p] == "/" || t[p] == "%"))
            {
                string op = t[p++];
                int r = ParseUnary();
                v = op == "*" ? v * r : op == "/" ? (r == 0 ? 0 : v / r) : (r == 0 ? 0 : v % r);
            }
            return v;
        }
        int ParseUnary()
        {
            if (p < t.Count && t[p] == "!")
            {
                p++;
                return ParseUnary() == 0 ? 1 : 0;
            }
            if (p < t.Count && t[p] == "-") { p++; return -ParseUnary(); }
            if (p >= t.Count) return 0;
            string tok = t[p++];
            if (tok == "(")
            {
                int v = ParseOr();
                if (p < t.Count && t[p] == ")") p++;
                return v;
            }
            if (int.TryParse(tok, out int n)) return n;
            return 0;
        }
        try
        {
            return ParseOr();
        }
        catch (Exception)
        {
            throw new GlslException(lineNo, "#if 表达式无法求值：" + expr);
        }
    }
}
