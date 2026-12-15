// SPDX-License-Identifier: MIT
using System.Text;

namespace FeatherRender.Glsl;

public enum TokenKind : byte { Ident, IntLit, FloatLit, Punct, End }

public readonly record struct Token(TokenKind Kind, string Text, int IntValue, float FloatValue, int Line);

/// <summary>GLSL 词法分析：标识符、数值字面量、运算符；注释与 <c>#version / #extension</c> 等指令行直接跳过。</summary>
public sealed class Lexer
{
    private readonly string _src;
    private int _pos;
    private int _line = 1;
    private readonly List<Token> _tokens = new();

    private static readonly string[] MultiPunct =
    [
        "<<=", ">>=", "++", "--", "+=", "-=", "*=", "/=", "%=", "&=", "|=", "^=",
        "==", "!=", "<=", ">=", "&&", "||", "<<", ">>", "^^",
    ];

    public Lexer(string src) => _src = src;

    public static List<Token> Tokenize(string src) => new Lexer(src).Run();

    private char Peek(int ahead = 0) => _pos + ahead < _src.Length ? _src[_pos + ahead] : '\0';

    private List<Token> Run()
    {
        bool lineStart = true;
        while (_pos < _src.Length)
        {
            char c = _src[_pos];

            if (c == '\n') { _line++; _pos++; lineStart = true; continue; }
            if (c == ' ' || c == '\t' || c == '\r') { _pos++; continue; }

            // 行首的 # 指令：整行忽略（#version / #extension / #pragma ...）
            if (c == '#' && lineStart)
            {
                while (_pos < _src.Length && _src[_pos] != '\n') _pos++;
                continue;
            }

            // 注释
            if (c == '/' && Peek(1) == '/') { while (_pos < _src.Length && _src[_pos] != '\n') _pos++; continue; }
            if (c == '/' && Peek(1) == '*')
            {
                _pos += 2;
                while (_pos < _src.Length && !(_src[_pos] == '*' && Peek(1) == '/'))
                {
                    if (_src[_pos] == '\n') _line++;
                    _pos++;
                }
                _pos = Math.Min(_pos + 2, _src.Length);
                continue;
            }

            lineStart = false;

            if (char.IsLetter(c) || c == '_')
            {
                int start = _pos;
                while (_pos < _src.Length && (char.IsLetterOrDigit(_src[_pos]) || _src[_pos] == '_')) _pos++;
                _tokens.Add(new Token(TokenKind.Ident, _src[start.._pos], 0, 0, _line));
                continue;
            }

            if (char.IsDigit(c) || (c == '.' && char.IsDigit(Peek(1))))
            {
                LexNumber();
                continue;
            }

            bool matched = false;
            foreach (var op in MultiPunct)
            {
                if (string.CompareOrdinal(_src, _pos, op, 0, op.Length) == 0)
                {
                    _tokens.Add(new Token(TokenKind.Punct, op, 0, 0, _line));
                    _pos += op.Length;
                    matched = true;
                    break;
                }
            }
            if (matched) continue;

            if ("+-*/%=<>!&|^~?:,;(){}[].".Contains(c))
            {
                _tokens.Add(new Token(TokenKind.Punct, c.ToString(), 0, 0, _line));
                _pos++;
                continue;
            }

            throw new GlslException(_line, $"无法识别的字符 '{c}'");
        }

        _tokens.Add(new Token(TokenKind.End, "", 0, 0, _line));
        return _tokens;
    }

    private void LexNumber()
    {
        int start = _pos;
        bool isFloat = false;
        while (char.IsDigit(Peek())) _pos++;
        if (Peek() == '.') { isFloat = true; _pos++; while (char.IsDigit(Peek())) _pos++; }
        if (Peek() == 'e' || Peek() == 'E')
        {
            int save = _pos;
            _pos++;
            if (Peek() == '+' || Peek() == '-') _pos++;
            if (char.IsDigit(Peek()))
            {
                isFloat = true;
                while (char.IsDigit(Peek())) _pos++;
            }
            else _pos = save;
        }
        if (Peek() == 'f' || Peek() == 'F') { isFloat = true; _pos++; }

        string text = _src[start.._pos];
        if (isFloat)
        {
            float f = float.Parse(text.TrimEnd('f', 'F'), System.Globalization.CultureInfo.InvariantCulture);
            _tokens.Add(new Token(TokenKind.FloatLit, text, 0, f, _line));
        }
        else
        {
            int v = int.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
            _tokens.Add(new Token(TokenKind.IntLit, text, v, v, _line));
        }
    }
}

public sealed class GlslException : Exception
{
    public int Line { get; }
    public GlslException(int line, string message) : base($"ERROR: 0:{line}: {message}") => Line = line;
}
