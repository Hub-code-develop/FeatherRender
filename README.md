# FeatherRender

**用纯 C# 从头实现的 OpenGL。** 不是绑定、不 P/Invoke、不打包 Mesa —— 从 GLSL 编译器到光栅化器全部是托管代码，`dotnet run` 就能画东西 awa

> Byta（OpenGL 的 C 绑定封装）已弃用并归档，继任者就是这个仓库。OpenGL 规范停在 4.6，我们干脆把它整个搬进 C#。

## 现在能跑什么

`GL` 类的函数名和常量与 OpenGL 官方一致，写过 GL 的人基本不用重新学：

| 模块 | 状态 |
|---|---|
| 对象模型：Buffer / VAO / Texture2D / Renderbuffer / FBO / Shader / Program | 已实现 |
| 状态机：viewport、scissor、depth test、cull face、blend、color/depth mask、clear | 已实现 |
| 绘制：`glDrawArrays`、`glDrawElements`、实例化（`glVertexAttribDivisor`）、Triangle Strip/Fan | 已实现 |
| GLSL 预处理：`#moj_import` / `#include`（回调解析）、`#define` / `#undef`、`#ifdef / #ifndef / #if / #elif / #else / #endif` | 已实现 |
| GLSL 语言：`layout(location)`、`in/out/uniform`、UBO 块（匿名与命名实例 `lightmapInfo.X`）、`const` 与常量数组、全局变量、自定义函数（参数/返回值/`sampler2D` 参数）、`if/else`、`for/while/do`、`break/continue/return`、`discard`、标量/向量/矩阵运算、swizzle、下标（向量/矩阵列/数组）、三目、位运算、`++/--`、构造器、`texture/texelFetch/textureProj` 与常用数学函数 | 已实现 |
| 线性代数：GLSL 解释执行（AST 树遍历） | 已实现，速度不快但结果正确 |
| 光栅化：透视校正插值、深度测试、alpha 混合、最近邻采样 | 已实现 |
| 近平面裁剪、模板缓冲、MSAA、点/线图元、纹理过滤、GLSL 结构体 / `switch` / 带参宏 / uniform 数组、`flat` 插值限定符 | 尚未实现（会明确报错或按平滑插值处理） |

测试套件 **36 项全过**，覆盖清屏、缓冲往返、着色器报错日志、uniform 读回、FBO 完整性、VAO 索引状态、三角形绘制、深度测试、实例化、varying 插值 + 纹理采样、alpha 混合，以及地形风格着色器（`#moj_import` + UBO + 自定义函数 + 命名块实例 + `ALPHA_CUTOUT`+`discard`）、循环 / 常量数组 / 全局数组 / 三目与位运算：

```bash
dotnet run --project tests/FeatherRender.Tests -c Release
# 运行时     ：.NET 10.0.11
# 进程原生库 ：未加载任何非系统原生库
# 全部通过：36 项
```

## 写起来是这样

```csharp
using FeatherRender;

GL.Initialize(256, 256);                 // 无窗口软件上下文：默认帧缓冲 256×256 RGBA8 + 深度
GL.glClearColor(0f, 0f, 0f, 1f);
GL.glClear(GL.GL_COLOR_BUFFER_BIT | GL.GL_DEPTH_BUFFER_BIT);

uint shader = GL.glCreateShader(GL.GL_VERTEX_SHADER);
GL.glShaderSource(shader, """
    #version 330 core
    layout(location = 0) in vec2 aPos;
    void main() { gl_Position = vec4(aPos, 0.0, 1.0); }
    """);
GL.glCompileShader(shader);
if (GL.glGetShaderiv(shader, GL.GL_COMPILE_STATUS) == 0)
    Console.WriteLine(GL.glGetShaderInfoLog(shader));   // "ERROR: 0:1: ..."

byte[] pixels = GL.glReadPixels(0, 0, 256, 256);        // 取回 RGBA8 像素（行 0 为底部）
```

## 设计

```
src/FeatherRender/
├── GL.State.cs      常量、上下文状态、缓冲 / VAO / 纹理 / 帧缓冲
├── GL.Shader.cs     着色器、程序链接、uniform
├── GL.Draw.cs       清屏、绘制入口、glReadPixels
├── Rasterizer.cs    顶点处理 → 三角形装配 → 光栅化 → 逐片元处理 → 混合写回
└── Glsl/
    ├── Lexer.cs     词法分析（注释 / #version 指令跳过）
    ├── Parser.cs    递归下降语法分析，生成 AST
    ├── Ast.cs       表达式 / 语句节点，直接解释执行
    ├── Value.cs     标量 / 向量 / 矩阵值类型与运算
    └── Ops.cs       复合赋值、内建数学函数
```

整条管线零原生依赖：`GL.dll` 一个文件就能跑。目前是单线程、单上下文、无窗口的软件实现。

## 冒充 OpenGL（libGL）

FeatherRender 也能编译成一个**假的系统 OpenGL 库**，让现成的 GL 程序（包括原版 Minecraft）以为自己在调用 OpenGL：

```bash
dotnet publish src/FeatherRender.Native/FeatherRender.Native.csproj -c Release -r osx-arm64
# → bin/Release/net10.0/osx-arm64/publish/libGL.dylib
```

- `tools/gl_abi/gen_gl_abi.py`：读官方 `gl.xml`，生成 **GL 4.5 core + KHR_debug（含 ARB/EXT 调试别名）全部 715 条命令**的
  `[UnmanagedCallersOnly]` C ABI 导出（`GlExports.g.cs`），并扫描 `GlAbi.cs` / `GlAbi.Modern.cs` 里手写的适配器，
  其余命令自动生成 stub（`GlAbiStubs.g.cs`，调用会记录一次到 stderr）。目前 192 条转发到已有的 FeatherRender 实现。
- `fr_gl_initialize(width, height)` / `fr_gl_stub_report(buf, len)`：给宿主（将来的假 GLFW / 测试程序）用的非标准扩展入口。
- `tests/McGlHarness/run.sh`：**纯 C 程序** `dlopen` 这个 `libGL.dylib`，只用标准 GL 入口（`glClear`、`glShaderSource`、
  `glDrawArrays`、`glReadPixels`…）画一个三角形并校验像素，再从 C 侧验证 `GL_KHR_debug` 回调与 DSA 命名缓冲，证明这层伪装对调用方透明。
- `tools/mc_manifest.py`：扫描器——解析原版客户端 jar 的 class 常量池，统计 Minecraft 实际引用的 LWJGL GL 方法、
  映射回 C 入口并对比当前覆盖度，再扫 `assets/minecraft/shaders` 的 GLSL 特性。结果见 `docs/mc-gl-coverage.md`
  （1.21.8：113 个 GL 入口已全部适配，stub 0 / 缺失 0）。

## 用原版着色器自检 GLSL 前端

`tools/McGlslCheck` 直接读取原版 Minecraft 客户端 jar（或解包目录），把 `assets/minecraft/shaders` 下的全部 `.vsh/.fsh` 用
FeatherRender 的 GLSL 前端编译（`#moj_import <minecraft:…>` 从 jar 内的 `include/*.glsl` 解析），再按同名 `vsh+fsh` 配对链接：

```bash
dotnet run --project tools/McGlslCheck -c Release -- ~/.minecraftx/versions/1.21.8/1.21.8.jar
# 着色器文件 88 个（core 73 / post 15），include 6 个
# 单独编译（含按需配对）：通过 164 次，失败 0 次；顶点+片元配对链接：通过 38 对，失败 0 对
```

运行时侧对应两个新钩子：`GL.ShaderIncludeResolver`（把 `<minecraft:fog.glsl>` 解析成源码）与 `GL.ShaderDefines`
（等价于在源码前加 `#define`，例如 MC 的 `ALPHA_CUTOUT`、`PORTAL_LAYERS`）。

## 路线图

- [ ] 真正的裁剪平面裁剪（现在 w ≤ 0 的三角形整片丢弃）
- [x] GLSL：`#moj_import` 预处理、自定义函数、`for/while`、常量/局部/全局数组、UBO、`discard`、三目与位运算（原版 1.21.8 的 88 个着色器全部通过编译、38 对程序全部链接成功）
- [ ] GLSL：结构体、`switch`、带参数的宏、`gl_FragDepth`、`flat` 插值
- [ ] 性能：从 AST 解释改到字节码 / 表达式编译（LINQ Expression 或 IL Emit），内循环用 `Vector128` 加速
- [ ] 纹理：线性过滤、mipmap；渲染：点/线图元、模板缓冲、MSAA
- [ ] 窗口系统后端（把 `glReadPixels` 的结果贴到窗口 / Blazor Canvas）
- [ ] 打包成 NuGet：`FeatherRender`
- [x] 冒充 OpenGL：GLSL 已能编译全部原版着色器；导出面已扩到 GL 4.5 core + KHR_debug（DSA / UBO std140 回填 / sync / PBO / debug 回调），MC 的 113 个 GL 入口全部适配
- [ ] 冒充 OpenGL 下一步：假 GLFW（窗口 / 输入 / 上下文）与画面呈现 → 启动原版 MC

## 与 Byta 的关系

[Byta](https://github.com/Hub-Game-develop/Byta) 是上一代方案——对系统 / 内置 Mesa 的 C 实现做零开销封装，已弃用并归档。FeatherRender 走的是另一条路：**不借别人的 OpenGL，自己写一个。**

## 许可

MIT © 2026 Hub-code-develop
