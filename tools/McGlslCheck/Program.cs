// SPDX-License-Identifier: MIT
// 用 FeatherRender 的 GLSL 前端编译原版 Minecraft 客户端 jar 里的全部着色器，并按顶点/片元配对链接。
// 用法：dotnet run --project tools/McGlslCheck -c Release -- <1.21.8.jar|解包目录> [--define K=V]... [--verbose]
using System.IO.Compression;
using System.Text.RegularExpressions;
using FeatherRender;

string? root = null;
var defines = new Dictionary<string, string>();
bool verbose = false;
for (int i = 0; i < args.Length; i++)
{
    if (args[i] == "--define" && i + 1 < args.Length) { var kv = args[++i].Split('=', 2); defines[kv[0]] = kv.Length > 1 ? kv[1] : "1"; }
    else if (args[i] == "--verbose") verbose = true;
    else if (root is null) root = args[i];
}
if (root is null) { Console.Error.WriteLine("用法: McGlslCheck <1.21.8.jar | 解包目录> [--define K=V] [--verbose]"); return 2; }

// 预定义宏（MC 运行时会按 RenderPipeline 传入；这里给出缺省值以便独立编译）
if (!defines.ContainsKey("PORTAL_LAYERS")) defines["PORTAL_LAYERS"] = "15";

// 收集着色器源文件与 include
var files = new Dictionary<string, string>(); // "core/terrain.vsh" -> source
var includes = new Dictionary<string, string>(); // "fog.glsl" -> source

void LoadFromZip(string zipPath)
{
    using var z = ZipFile.OpenRead(zipPath);
    const string prefix = "assets/minecraft/shaders/";
    foreach (var e in z.Entries)
    {
        if (!e.FullName.StartsWith(prefix)) continue;
        string rel = e.FullName[prefix.Length..];
        if (rel.StartsWith("include/") && rel.EndsWith(".glsl"))
        {
            using var r = new StreamReader(e.Open());
            includes[Path.GetFileName(rel)] = r.ReadToEnd();
        }
        else if ((rel.StartsWith("core/") || rel.StartsWith("post/")) && (rel.EndsWith(".vsh") || rel.EndsWith(".fsh") || rel.EndsWith(".glsl")))
        {
            using var r = new StreamReader(e.Open());
            files[rel] = r.ReadToEnd();
        }
    }
}

if (File.Exists(root)) LoadFromZip(root);
else
{
    string sh = Path.Combine(root, "assets", "minecraft", "shaders");
    foreach (var f in Directory.EnumerateFiles(sh, "*", SearchOption.AllDirectories))
    {
        string rel = Path.GetRelativePath(sh, f).Replace('\\', '/');
        string txt = File.ReadAllText(f);
        if (rel.StartsWith("include/") && rel.EndsWith(".glsl")) includes[Path.GetFileName(rel)] = txt;
        else if ((rel.StartsWith("core/") || rel.StartsWith("post/")) && (rel.EndsWith(".vsh") || rel.EndsWith(".fsh") || rel.EndsWith(".glsl"))) files[rel] = txt;
    }
}

if (files.Count == 0) { Console.Error.WriteLine($"没有在 {root} 里找到着色器"); return 2; }

GL.Initialize(16, 16);
GL.ShaderDefines.Clear();
foreach (var kv in defines) GL.ShaderDefines[kv.Key] = kv.Value;
var typeCounts = new Dictionary<string, int>();
GL.ShaderIncludeResolver = target =>
{
    string key = target;
    int colon = key.IndexOf(':');
    if (colon >= 0) key = key[(colon + 1)..];
    string name = Path.GetFileName(key);
    return includes.TryGetValue(name, out var src) ? src : null;
};

int ok = 0, fail = 0, linkedOk = 0, linkedFail = 0;
var failures = new List<string>();
var errRe = new Regex(@"ERROR:\s*\d+:(\d+):\s*(.*)");

uint Compile(string name, string src, uint type)
{
    uint sh = GL.glCreateShader(type);
    GL.glShaderSource(sh, src);
    GL.glCompileShader(sh);
    bool good = GL.glGetShaderiv(sh, GL.GL_COMPILE_STATUS) != 0;
    if (good) { ok++; if (verbose) Console.WriteLine($"  [编译通过] {name}"); }
    else
    {
        fail++;
        string log = GL.glGetShaderInfoLog(sh).Trim().Replace("\n", " | ");
        failures.Add($"{name}: {log}");
        Console.WriteLine($"  [编译失败] {name}: {log}");
    }
    return good ? sh : 0;
}

foreach (var kv in files.OrderBy(k => k.Key, StringComparer.Ordinal))
{
    string rel = kv.Key;
    if (!rel.EndsWith(".vsh") && !rel.EndsWith(".fsh")) continue;
    string cat = rel.Split('/')[0];
    typeCounts[cat] = typeCounts.GetValueOrDefault(cat) + 1;
    bool vertex = rel.EndsWith(".vsh");
    Compile(rel, kv.Value, vertex ? GL.GL_VERTEX_SHADER : GL.GL_FRAGMENT_SHADER);
}

// 配对链接（同名 .vsh + .fsh）
var stems = new HashSet<string>();
foreach (var k in files.Keys)
    if (k.EndsWith(".vsh") || k.EndsWith(".fsh")) stems.Add(k[..^4]);
foreach (var stem in stems.OrderBy(s => s, StringComparer.Ordinal))
{
    string vkey = stem + ".vsh", fkey = stem + ".fsh";
    if (!files.ContainsKey(vkey) || !files.ContainsKey(fkey)) continue;
    uint vs = Compile(vkey, files[vkey], GL.GL_VERTEX_SHADER);
    uint fs = Compile(fkey, files[fkey], GL.GL_FRAGMENT_SHADER);
    if (vs == 0 || fs == 0) { linkedFail++; continue; }
    uint p = GL.glCreateProgram();
    GL.glAttachShader(p, vs);
    GL.glAttachShader(p, fs);
    GL.glLinkProgram(p);
    bool good = GL.glGetProgramiv(p, GL.GL_LINK_STATUS) != 0;
    if (good) { linkedOk++; if (verbose) Console.WriteLine($"  [链接通过] {stem}"); }
    else
    {
        linkedFail++;
        string log = GL.glGetProgramInfoLog(p).Trim().Replace("\n", " | ");
        failures.Add($"{stem} 链接: {log}");
        Console.WriteLine($"  [链接失败] {stem}: {log}");
    }
}

Console.WriteLine();
Console.WriteLine($"着色器文件 {files.Count(k => k.Key.EndsWith(".vsh") || k.Key.EndsWith(".fsh"))} 个（core {typeCounts.GetValueOrDefault("core")} / post {typeCounts.GetValueOrDefault("post")}），include {includes.Count} 个");
Console.WriteLine($"单独编译（含按需配对）：通过 {ok} 次，失败 {fail} 次；顶点+片元配对链接：通过 {linkedOk} 对，失败 {linkedFail} 对");
if (failures.Count > 0)
{
    Console.WriteLine("失败列表：");
    foreach (var f in failures) Console.WriteLine("  " + f);
}
return fail == 0 && linkedFail == 0 ? 0 : 1;
