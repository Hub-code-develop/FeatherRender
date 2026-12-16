// SPDX-License-Identifier: MIT
using System.Text;

namespace FeatherRender;

// GL.State.cs  —— 常量 / 状态 / 缓冲·VAO·纹理·帧缓冲
// GL.Shader.cs —— 着色器 / 程序 / uniform / UBO 回填
// GL.Draw.cs   —— 绘制、清屏、像素读取
// GL.Modern.cs —— GL 4.5：DSA / UBO / sync / PBO / blit
// GL.Debug.cs  —— KHR_debug
// GL.Profile.cs—— 渲染器伪装档案（本文件）：FR 向调用方如何自我介绍

/// <summary>
/// 渲染器伪装档案：决定 <c>glGetString</c> / <c>glGetIntegerv</c> 里 FR 对外报出的
/// 厂商、渲染器名、版本号、GLSL 版本、扩展列表与 profile 类型。
/// 默认档案如实自报 FeatherRender；<see cref="GL.Disguise(string)"/> 可以按名字切换到目标渲染器身份，
/// 或传入 <c>key = value</c> 清单做任意自定义（伪装成别的驱动/版本）。
/// </summary>
public sealed record RendererProfile
{
    /// <summary>档案名（清单里的 <c>name</c>）。</summary>
    public string Name { get; init; } = "featherrender";

    /// <summary>目标渲染 API。当前 FR 只能实现 OpenGL，其他值会被拒绝。</summary>
    public string Api { get; init; } = "opengl";

    /// <summary>核心 profile（true）或兼容 profile（false），对应 <c>GL_CONTEXT_PROFILE_MASK</c>。</summary>
    public bool CoreProfile { get; init; } = true;

    public int Major { get; init; } = 4;
    public int Minor { get; init; } = 5;

    public string Vendor { get; init; } = "Hub-code-develop";
    public string Renderer { get; init; } = "FeatherRender Software Rasterizer";
    public string Version { get; init; } = "4.5.0 FeatherRender";
    public string ShadingLanguageVersion { get; init; } = "4.50 FeatherRender";

    /// <summary>对外声明的扩展列表（<c>glGetString(GL_EXTENSIONS)</c> 的逐项形式）。</summary>
    public string[] Extensions { get; init; } = DefaultExtensions;

    public static string[] DefaultExtensions { get; } =
        ["GL_KHR_debug", "GL_ARB_debug_output", "GL_EXT_debug_label", "GL_EXT_debug_marker"];

    /// <summary>一行摘要，给日志与 <c>fr_gl_persona()</c> 用。</summary>
    public string Describe()
    {
        var sb = new StringBuilder();
        sb.Append(Api).Append(' ').Append(Major).Append('.').Append(Minor)
          .Append(CoreProfile ? " (core)" : " (compat)")
          .Append(" | ").Append(Vendor).Append(" | ").Append(Renderer).Append(" | ").Append(Version);
        return sb.ToString();
    }
}

public static partial class GL
{
    // ---------------------------------------------------------------- 伪装相关 GL 常量

    public const uint GL_VENDOR = 0x1F00;
    public const uint GL_RENDERER = 0x1F01;
    public const uint GL_VERSION = 0x1F02;
    public const uint GL_EXTENSIONS = 0x1F03;
    public const uint GL_SHADING_LANGUAGE_VERSION = 0x8B8C;
    public const uint GL_NUM_EXTENSIONS = 0x821D;
    public const uint GL_CONTEXT_PROFILE_MASK = 0x9126;
    public const uint GL_CONTEXT_CORE_PROFILE_BIT = 0x00000001;
    public const uint GL_CONTEXT_COMPATIBILITY_PROFILE_BIT = 0x00000002;

    /// <summary>环境变量：程序没有调用 <c>fr_gl_disguise</c> 也能在启动时指定伪装（预设名 / 清单 / @文件）。</summary>
    public const string DisguiseEnvironmentVariable = "FR_RENDERER";

    private static readonly object s_personaLock = new();
    private static RendererProfile s_persona = BuiltinProfile("opengl-4.5", core: true);
    private static int s_personaGeneration = 1;
    private static bool s_personaEnvChecked;

    /// <summary>当前生效的伪装档案（首次访问时读取 <c>FR_RENDERER</c>）。</summary>
    public static RendererProfile Persona
    {
        get
        {
            EnsurePersonaFromEnvironment();
            lock (s_personaLock) return s_persona;
        }
    }

    /// <summary>档案每被成功替换一次就 +1，原生层据此让字符串缓存失效。</summary>
    public static int PersonaGeneration
    {
        get { lock (s_personaLock) return s_personaGeneration; }
    }

    /// <summary>
    /// 让 FR 伪装成目标渲染器。<paramref name="target"/> 可以是：
    /// <list type="bullet">
    /// <item>预设名：<c>featherrender</c>（默认，如实自报）、<c>opengl-3.3</c>、<c>opengl-4.5</c>、<c>opengl-4.6</c>（可带 <c>-core</c> / <c>-compat</c> 后缀）；</item>
    /// <item><c>key = value</c> 清单文本（多行或 <c>;</c> 分隔，键：name / api / profile / major / minor / vendor / renderer / version / glsl / extension）；只写想改的键即可，其余沿用当前档案；</item>
    /// <item><c>@路径</c>：从文件读清单。</item>
    /// </list>
    /// 失败抛 <see cref="FormatException"/>；不想处理异常用 <see cref="TryDisguise"/>。
    /// </summary>
    public static void Disguise(string target)
    {
        if (!TryDisguise(target, out string error)) throw new FormatException(error);
    }

    /// <summary>同 <see cref="Disguise"/>，但不抛异常；失败时档案保持不变并给出原因。</summary>
    public static bool TryDisguise(string target, out string error)
    {
        EnsurePersonaFromEnvironment();
        lock (s_personaLock)
        {
            if (!ResolveProfile(target ?? "", s_persona, out RendererProfile? next, out error)) return false;
            s_persona = next!;
            s_personaGeneration++;
            return true;
        }
    }

    /// <summary>撤销伪装，恢复如实自报的 FeatherRender 默认档案。</summary>
    public static void Undisguise()
    {
        lock (s_personaLock)
        {
            s_persona = BuiltinProfile("opengl-4.5", core: true);
            s_personaGeneration++;
            s_personaEnvChecked = true; // 撤销后不再被环境变量覆盖
        }
    }

    /// <summary>列出内置预设名。</summary>
    public static IReadOnlyList<string> DisguisePresets { get; } =
        ["featherrender", "opengl-3.3", "opengl-4.5", "opengl-4.6"];

    private static void EnsurePersonaFromEnvironment()
    {
        if (s_personaEnvChecked) return;
        lock (s_personaLock)
        {
            if (s_personaEnvChecked) return;
            s_personaEnvChecked = true;
            string? env = Environment.GetEnvironmentVariable(DisguiseEnvironmentVariable);
            if (string.IsNullOrWhiteSpace(env)) return;
            if (ResolveProfile(env.Trim(), s_persona, out RendererProfile? next, out string error))
            {
                s_persona = next!;
                s_personaGeneration++;
            }
            else
            {
                Console.Error.WriteLine($"[FeatherRender] {DisguiseEnvironmentVariable} 不是有效的伪装目标，保持默认：{error}");
            }
        }
    }

    // ---------------------------------------------------------------- 解析：预设 / 清单文本 / @文件

    private static RendererProfile BuiltinProfile(string preset, bool core)
    {
        (int major, int minor) = preset switch
        {
            "opengl-3.3" => (3, 3),
            "opengl-4.6" => (4, 6),
            _ => (4, 5),
        };
        return new RendererProfile
        {
            Name = preset,
            Api = "opengl",
            CoreProfile = core,
            Major = major,
            Minor = minor,
            Vendor = "Hub-code-develop",
            Renderer = "FeatherRender Software Rasterizer",
            Version = $"{major}.{minor}.0 FeatherRender",
            ShadingLanguageVersion = $"{major}.{minor}0 FeatherRender",
        };
    }

    private static bool ResolveProfile(string target, RendererProfile baseline, out RendererProfile? result, out string error)
    {
        result = null;
        error = "";
        string text = target.Trim();
        if (text.Length == 0) { error = "伪装目标为空"; return false; }

        if (text[0] == '@')
        {
            string path = text[1..].Trim();
            if (!File.Exists(path)) { error = $"伪装清单文件不存在：{path}"; return false; }
            try { text = File.ReadAllText(path).Trim(); }
            catch (Exception ex) { error = $"读取伪装清单失败：{ex.Message}"; return false; }
        }

        // 单行、无 '=' 的是预设名；含 '=' 或换行的按清单解析。
        if (!text.Contains('=') && !text.Contains('\n') && !text.Contains(';'))
            return ResolvePreset(text, out result, out error);

        return ParseManifest(text, baseline, out result, out error);
    }

    private static bool ResolvePreset(string name, out RendererProfile? result, out string error)
    {
        result = null;
        error = "";
        string key = name.Trim().ToLowerInvariant();
        bool core = true;
        if (key.EndsWith("-core", StringComparison.Ordinal)) key = key[..^5];
        else if (key.EndsWith("-compat", StringComparison.Ordinal)) { key = key[..^7]; core = false; }
        else if (key.EndsWith("-compatibility", StringComparison.Ordinal)) { key = key[..^14]; core = false; }

        if (key is "featherrender" or "default" or "opengl-3.3" or "opengl-4.5" or "opengl-4.6")
        {
            result = BuiltinProfile(key == "default" ? "opengl-4.5" : key, core);
            return true;
        }
        error = $"未知的伪装预设：{name}（可用：{string.Join(" / ", DisguisePresets)}，可加 -core / -compat；也可直接传 key = value 清单）";
        return false;
    }

    private static bool ParseManifest(string text, RendererProfile baseline, out RendererProfile? result, out string error)
    {
        result = null;
        error = "";

        string name = baseline.Name;
        string api = baseline.Api;
        bool core = baseline.CoreProfile;
        int major = baseline.Major, minor = baseline.Minor;
        string vendor = baseline.Vendor, renderer = baseline.Renderer;
        string version = baseline.Version, glsl = baseline.ShadingLanguageVersion;
        bool versionSet = false, glslSet = false, sizeSet = false;
        var extensions = new List<string>(baseline.Extensions);

        foreach (string rawLine in text.Split(['\n', '\r', ';'], StringSplitOptions.RemoveEmptyEntries))
        {
            string line = rawLine;
            int hash = line.IndexOf('#');
            if (hash >= 0) line = line[..hash];
            line = line.Trim();
            if (line.Length == 0) continue;

            int eq = line.IndexOf('=');
            if (eq <= 0) { error = $"清单行缺少 '='：{line}"; return false; }
            string key = line[..eq].Trim().ToLowerInvariant();
            string value = line[(eq + 1)..].Trim();

            switch (key)
            {
                case "name":
                    name = value;
                    break;
                case "api":
                    if (!value.Equals("opengl", StringComparison.OrdinalIgnoreCase))
                    {
                        error = $"不支持的渲染 API：{value}（FeatherRender 目前只能伪装 OpenGL）";
                        return false;
                    }
                    api = "opengl";
                    break;
                case "profile":
                    switch (value.ToLowerInvariant())
                    {
                        case "core": core = true; break;
                        case "compat": case "compatibility": core = false; break;
                        default: error = $"profile 只能是 core 或 compat：{value}"; return false;
                    }
                    break;
                case "major":
                    if (!int.TryParse(value, out major) || major is < 1 or > 9) { error = $"major 无效：{value}"; return false; }
                    sizeSet = true;
                    break;
                case "minor":
                    if (!int.TryParse(value, out minor) || minor is < 0 or > 9) { error = $"minor 无效：{value}"; return false; }
                    sizeSet = true;
                    break;
                case "vendor": vendor = value; break;
                case "renderer": renderer = value; break;
                case "version": version = value; versionSet = true; break;
                case "glsl": glsl = value; glslSet = true; break;
                case "extension":
                case "extensions":
                    foreach (string ext in value.Split([' ', '\t', ','], StringSplitOptions.RemoveEmptyEntries))
                        if (!extensions.Contains(ext, StringComparer.Ordinal)) extensions.Add(ext);
                    break;
                default:
                    error = $"清单里有未知键：{key}";
                    return false;
            }
        }

        // 只改了 major/minor 而没写 version/glsl 时，按 FeatherRender 的风格补出对应版本串。
        if (sizeSet && !versionSet) version = $"{major}.{minor}.0 FeatherRender";
        if (sizeSet && !glslSet) glsl = $"{major}.{minor}0 FeatherRender";

        result = baseline with
        {
            Name = name,
            Api = api,
            CoreProfile = core,
            Major = major,
            Minor = minor,
            Vendor = vendor,
            Renderer = renderer,
            Version = version,
            ShadingLanguageVersion = glsl,
            Extensions = extensions.ToArray(),
        };
        return true;
    }
}
