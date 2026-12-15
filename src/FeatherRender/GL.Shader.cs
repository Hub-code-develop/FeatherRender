// SPDX-License-Identifier: MIT
using FeatherRender.Glsl;

namespace FeatherRender;

public static unsafe partial class GL
{
    /// <summary>着色器 include 解析回调（#moj_import &lt;minecraft:fog.glsl&gt; / #include "x.glsl"）。返回 null 表示找不到。</summary>
    public static Func<string, string?>? ShaderIncludeResolver;

    /// <summary>编译着色器时预定义的宏（等价于在源码前加若干 #define）。</summary>
    public static readonly Dictionary<string, string> ShaderDefines = new();

    // ---------------------------------------------------------------- 着色器对象

    public static uint glCreateShader(uint type)
    {
        EnsureInitialized();
        if (type is not (GL_VERTEX_SHADER or GL_FRAGMENT_SHADER)) { SetError(GL_INVALID_ENUM); return 0; }
        uint id = s_nextShader++;
        s_shaders[id] = new ShaderObject { Type = type };
        return id;
    }

    public static void glShaderSource(uint shader, string source)
    {
        if (!s_shaders.TryGetValue(shader, out var s)) { SetError(GL_INVALID_OPERATION); return; }
        s.Source = source;
        s.Compiled = false;
        s.Unit = null;
        s.InfoLog = "";
    }

    public static void glCompileShader(uint shader)
    {
        if (!s_shaders.TryGetValue(shader, out var s)) { SetError(GL_INVALID_OPERATION); return; }
        try
        {
            s.Unit = Parser.Compile(s.Source, s.Type == GL_VERTEX_SHADER, ShaderIncludeResolver,
                ShaderDefines.Count == 0 ? null : ShaderDefines);
            s.Compiled = true;
            s.InfoLog = "";
        }
        catch (GlslException ex)
        {
            s.Compiled = false;
            s.Unit = null;
            s.InfoLog = ex.Message;
        }
        catch (Exception ex)
        {
            s.Compiled = false;
            s.Unit = null;
            s.InfoLog = "ERROR: 编译器内部错误：" + ex.Message;
        }
    }

    public static int glGetShaderiv(uint shader, uint pname)
    {
        if (!s_shaders.TryGetValue(shader, out var s)) { SetError(GL_INVALID_OPERATION); return 0; }
        return pname switch
        {
            GL_COMPILE_STATUS => s.Compiled ? 1 : 0,
            GL_INFO_LOG_LENGTH => s.InfoLog.Length + 1,
            GL_SHADER_TYPE => (int)s.Type,
            _ => 0,
        };
    }

    public static string glGetShaderInfoLog(uint shader) => s_shaders.TryGetValue(shader, out var s) ? s.InfoLog : "";

    public static void glDeleteShader(uint shader)
    {
        s_shaders.Remove(shader);
        foreach (var p in s_programs.Values) p.Attached.Remove(shader);
    }

    public static void glAttachShader(uint program, uint shader)
    {
        if (!s_programs.TryGetValue(program, out var p) || !s_shaders.ContainsKey(shader)) { SetError(GL_INVALID_OPERATION); return; }
        if (!p.Attached.Contains(shader)) p.Attached.Add(shader);
    }

    public static void glDetachShader(uint program, uint shader)
    {
        if (s_programs.TryGetValue(program, out var p)) p.Attached.Remove(shader);
    }

    // ---------------------------------------------------------------- 程序对象

    public static uint glCreateProgram()
    {
        EnsureInitialized();
        uint id = s_nextProgram++;
        s_programs[id] = new ProgramObject();
        return id;
    }

    public static void glDeleteProgram(uint program)
    {
        s_programs.Remove(program);
        if (s_boundProgram == program) s_boundProgram = 0;
    }

    public static void glBindAttribLocation(uint program, uint index, string name)
    {
        if (!s_programs.TryGetValue(program, out var p)) { SetError(GL_INVALID_OPERATION); return; }
        if (index >= MaxAttribs) { SetError(GL_INVALID_VALUE); return; }
        p.AttribBindings[name] = index;
    }

    public static void glLinkProgram(uint program)
    {
        if (!s_programs.TryGetValue(program, out var p)) { SetError(GL_INVALID_OPERATION); return; }
        p.Linked = false;
        p.Data = null;

        ShaderObject? vs = null, fs = null;
        foreach (uint sid in p.Attached)
        {
            if (!s_shaders.TryGetValue(sid, out var sh)) continue;
            if (sh.Type == GL_VERTEX_SHADER) vs = sh;
            else if (sh.Type == GL_FRAGMENT_SHADER) fs = sh;
        }

        if (vs?.Unit is null || fs?.Unit is null)
        {
            p.InfoLog = "ERROR: 链接失败：缺少可用的" + (vs?.Unit is null ? "顶点" : "片元") + "着色器（是否忘记编译？）";
            return;
        }
        if (!vs.Compiled || !fs.Compiled)
        {
            p.InfoLog = "ERROR: 链接失败：着色器未成功编译";
            return;
        }

        var data = new LinkedProgramData { Vertex = vs.Unit, Fragment = fs.Unit };

        // 合并 uniform（同名必须同类型）
        var names = new List<string>();
        var types = new List<VType>();
        var locByName = new Dictionary<string, int>();
        for (int i = 0; i < vs.Unit.UniformTypes.Length; i++)
        {
            string n = vs.Unit.UniformNames[i];
            locByName[n] = names.Count;
            names.Add(n); types.Add(vs.Unit.UniformTypes[i]);
        }
        for (int i = 0; i < fs.Unit.UniformTypes.Length; i++)
        {
            string n = fs.Unit.UniformNames[i];
            if (locByName.TryGetValue(n, out int existing))
            {
                if (types[existing] != fs.Unit.UniformTypes[i])
                {
                    p.InfoLog = $"ERROR: 链接失败：uniform '{n}' 在顶点与片元着色器中的类型不一致";
                    return;
                }
            }
            else
            {
                locByName[n] = names.Count;
                names.Add(n); types.Add(fs.Unit.UniformTypes[i]);
            }
        }

        data.UniformNames = names.ToArray();
        data.UniformTypes = types.ToArray();
        data.VertexUniformMap = new int[names.Count];
        data.FragmentUniformMap = new int[names.Count];
        data.VertexUniformValues = new Value[vs.Unit.UniformTypes.Length];
        data.FragmentUniformValues = new Value[fs.Unit.UniformTypes.Length];
        for (int i = 0; i < vs.Unit.UniformTypes.Length; i++) data.VertexUniformValues[i] = DefaultUniform(vs.Unit.UniformTypes[i]);
        for (int i = 0; i < fs.Unit.UniformTypes.Length; i++) data.FragmentUniformValues[i] = DefaultUniform(fs.Unit.UniformTypes[i]);
        foreach (var kv in locByName)
        {
            data.UniformLocations[kv.Key] = kv.Value;
            int loc = kv.Value;
            data.VertexUniformMap[loc] = -1;
            data.FragmentUniformMap[loc] = -1;
            for (int i = 0; i < vs.Unit.UniformTypes.Length; i++) if (vs.Unit.UniformNames[i] == kv.Key) data.VertexUniformMap[loc] = i;
            for (int i = 0; i < fs.Unit.UniformTypes.Length; i++) if (fs.Unit.UniformNames[i] == kv.Key) data.FragmentUniformMap[loc] = i;
        }

        // 顶点属性 location：layout 指定值可被 glBindAttribLocation 覆盖
        data.AttribSlotMap = new int[MaxAttribs];
        Array.Fill(data.AttribSlotMap, -1);
        for (int k = 0; k < vs.Unit.InputTypes.Length; k++)
        {
            if (vs.Unit.InputTypes[k] == VType.Void) continue;
            string name = vs.Unit.InputNames[k];
            int loc = p.AttribBindings.TryGetValue(name, out uint bound) ? (int)bound : k;
            if (loc >= MaxAttribs) { SetError(GL_INVALID_VALUE); continue; }
            data.AttribSlotMap[loc] = k;
        }

        // 片元输入 ← 顶点输出（按变量名匹配）
        data.FragmentInputMap = new int[fs.Unit.InputTypes.Length];
        data.VertexOutputCount = vs.Unit.OutputTypes.Length;
        for (int j = 0; j < fs.Unit.InputTypes.Length; j++)
        {
            data.FragmentInputMap[j] = -1;
            string name = fs.Unit.InputNames[j];
            for (int k = 0; k < vs.Unit.OutputNames.Length; k++)
            {
                if (vs.Unit.OutputNames[k] == name)
                {
                    if (vs.Unit.OutputTypes[k] != fs.Unit.InputTypes[j])
                    {
                        p.InfoLog = $"ERROR: 链接失败：varying '{name}' 在顶点输出（{vs.Unit.OutputTypes[k]}）与片元输入（{fs.Unit.InputTypes[j]}）中类型不一致";
                        return;
                    }
                    data.FragmentInputMap[j] = k;
                    break;
                }
            }
        }

        p.Data = data;
        p.Linked = true;
        p.InfoLog = "";
    }

    private static Value DefaultUniform(VType t) => t == VType.Sampler2D ? Value.Sampler(0) : Value.Zero(t);

    public static int glGetProgramiv(uint program, uint pname)
    {
        if (!s_programs.TryGetValue(program, out var p)) { SetError(GL_INVALID_OPERATION); return 0; }
        return pname switch
        {
            GL_LINK_STATUS => p.Linked ? 1 : 0,
            GL_INFO_LOG_LENGTH => p.InfoLog.Length + 1,
            GL_ACTIVE_UNIFORMS => p.Data?.UniformNames.Length ?? 0,
            _ => 0,
        };
    }

    public static string glGetProgramInfoLog(uint program) => s_programs.TryGetValue(program, out var p) ? p.InfoLog : "";

    public static void glValidateProgram(uint program) { }

    public static void glUseProgram(uint program)
    {
        EnsureInitialized();
        if (program != 0 && !s_programs.ContainsKey(program)) { SetError(GL_INVALID_OPERATION); return; }
        s_boundProgram = program;
    }

    internal static LinkedProgramData? CurrentProgramData =>
        s_programs.TryGetValue(s_boundProgram, out var p) && p.Linked ? p.Data : null;

    public static int glGetUniformLocation(uint program, string name) =>
        s_programs.TryGetValue(program, out var p) && p.Data is not null ? p.Data.GetUniformLocation(name) : -1;

    public static int glGetAttribLocation(uint program, string name)
    {
        if (!s_programs.TryGetValue(program, out var p) || p.Data is null) return -1;
        var u = p.Data.Vertex;
        for (int k = 0; k < u.InputTypes.Length; k++)
        {
            if (u.InputTypes[k] != VType.Void && u.InputNames[k] == name)
                return p.AttribBindings.TryGetValue(name, out uint b) ? (int)b : k;
        }
        return -1;
    }

    // ---------------------------------------------------------------- uniform 写入

    private static void WriteUniform(int location, ReadOnlySpan<float> values)
    {
        var data = CurrentProgramData;
        if (data is null || location < 0 || location >= data.UniformTypes.Length) return;
        var t = data.UniformTypes[location];
        var v = default(Value);
        v.Type = t;
        if (t == VType.Sampler2D)
        {
            v = Value.Sampler(values.Length > 0 ? (int)values[0] : 0);
        }
        else
        {
            int n = v.Count;
            for (int i = 0; i < n && i < values.Length; i++) v.F[i] = values[i];
        }
        int vi = data.VertexUniformMap[location];
        int fi = data.FragmentUniformMap[location];
        if (vi >= 0) data.VertexUniformValues[vi] = v;
        if (fi >= 0) data.FragmentUniformValues[fi] = v;
    }

    public static void glUniform1f(int location, float v0) => WriteUniform(location, [v0]);
    public static void glUniform2f(int location, float v0, float v1) => WriteUniform(location, [v0, v1]);
    public static void glUniform3f(int location, float v0, float v1, float v2) => WriteUniform(location, [v0, v1, v2]);
    public static void glUniform4f(int location, float v0, float v1, float v2, float v3) => WriteUniform(location, [v0, v1, v2, v3]);
    public static void glUniform1i(int location, int v0) => WriteUniform(location, [v0]);
    public static void glUniform2i(int location, int v0, int v1) => WriteUniform(location, [v0, v1]);
    public static void glUniform3i(int location, int v0, int v1, int v2) => WriteUniform(location, [v0, v1, v2]);
    public static void glUniform4i(int location, int v0, int v1, int v2, int v3) => WriteUniform(location, [v0, v1, v2, v3]);
    public static void glUniform1fv(int location, ReadOnlySpan<float> value) => WriteUniform(location, value);
    public static void glUniform2fv(int location, ReadOnlySpan<float> value) => WriteUniform(location, value);
    public static void glUniform3fv(int location, ReadOnlySpan<float> value) => WriteUniform(location, value);
    public static void glUniform4fv(int location, ReadOnlySpan<float> value) => WriteUniform(location, value);
    public static void glUniform1iv(int location, ReadOnlySpan<int> value) => WriteUniform(location, ToFloats(value));
    public static void glUniform2iv(int location, ReadOnlySpan<int> value) => WriteUniform(location, ToFloats(value));
    public static void glUniform3iv(int location, ReadOnlySpan<int> value) => WriteUniform(location, ToFloats(value));
    public static void glUniform4iv(int location, ReadOnlySpan<int> value) => WriteUniform(location, ToFloats(value));

    private static float[] ToFloats(ReadOnlySpan<int> src)
    {
        var f = new float[src.Length];
        for (int i = 0; i < src.Length; i++) f[i] = src[i];
        return f;
    }

    public static void glUniformMatrix2fv(int location, int count, bool transpose, ReadOnlySpan<float> value)
        => WriteMatrix(location, count, transpose, 2, value);
    public static void glUniformMatrix3fv(int location, int count, bool transpose, ReadOnlySpan<float> value)
        => WriteMatrix(location, count, transpose, 3, value);
    public static void glUniformMatrix4fv(int location, int count, bool transpose, ReadOnlySpan<float> value)
        => WriteMatrix(location, count, transpose, 4, value);

    private static void WriteMatrix(int location, int count, bool transpose, int n, ReadOnlySpan<float> value)
    {
        if (count != 1 || value.Length < n * n) return; // 均匀数组 / 非方阵暂不支持
        if (!transpose)
        {
            WriteUniform(location, value[..(n * n)]);
            return;
        }
        Span<float> t = stackalloc float[n * n];
        for (int c = 0; c < n; c++)
        for (int r = 0; r < n; r++)
            t[c * n + r] = value[r * n + c];
        WriteUniform(location, t);
    }

    public static void glGetUniformfv(uint program, int location, Span<float> data)
    {
        if (!s_programs.TryGetValue(program, out var p) || p.Data is null) { SetError(GL_INVALID_OPERATION); return; }
        var d = p.Data;
        if (location < 0 || location >= d.UniformTypes.Length) { SetError(GL_INVALID_VALUE); return; }
        Value v = d.VertexUniformMap[location] >= 0
            ? d.VertexUniformValues[d.VertexUniformMap[location]]
            : d.FragmentUniformValues[d.FragmentUniformMap[location]];
        int n = Math.Min(v.Count, data.Length);
        for (int i = 0; i < n; i++) data[i] = v.F[i];
    }
}
