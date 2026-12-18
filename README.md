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

测试套件 **62 项全过**，覆盖清屏、缓冲往返、着色器报错日志、uniform 读回、FBO 完整性、VAO 索引状态、三角形绘制、深度测试、实例化、varying 插值 + 纹理采样、alpha 混合，地形风格着色器（`#moj_import` + UBO + 自定义函数 + 命名块实例 + `ALPHA_CUTOUT`+`discard`）、循环 / 常量数组 / 全局数组 / 三目与位运算，以及 GL 4.5 的 DSA / PBO / UBO 回填 / KHR_debug 与**渲染器伪装档案**（`GL.Disguise` / 清单解析 / 恢复默认）：

```bash
dotnet run --project tests/FeatherRender.Tests -c Release
# 运行时     ：.NET 10.0.11
# 进程原生库 ：未加载任何非系统原生库
# 全部通过：62 项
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
- `fr_gl_initialize(width, height)` / `fr_gl_disguise(target)` / `fr_gl_persona()` / `fr_gl_stub_report(buf, len)`：给宿主（将来的假 GLFW / 测试程序 / 其他语言的调用者）用的非标准扩展入口。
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

## 不是 MC 专用：伪装档案 + 多语言接入 + 字节码劫持

那层假 `libGL` 是标准 C ABI，**任何能调 C 的语言**（C/C++、Python ctypes、Rust dlopen、Java FFM、Node ffi…）都能把它当系统 OpenGL 用。
FR 本身只做两件事：「冒充谁」和「怎么被塞进目标程序」。

### 1. 伪装成目标渲染器（显式声明）

开发者写一行代码，指定目标渲染器的名字或一份身份清单：

```csharp
using FeatherRender;
GL.Disguise("opengl-4.6");                    // 预设：featherrender / opengl-3.3 / opengl-4.5 / opengl-4.6（可加 -core / -compat）
GL.Disguise("""
    vendor = Acme Graphics                    # 只写想改的键，其余沿用当前档案
    renderer = Acme SoftGPU 9000
    version = 4.6.0 Acme
    major = 4; minor = 6
    extension = GL_ACME_soft_raster
    """);
GL.Undisguise();                              // 撤销，恢复如实自报
```

其他语言走同一个 C 入口（或干脆不调用，改用环境变量 `FR_RENDERER`）：

```c
int fr_gl_disguise(const char *target);       // 预设名 / key=value 清单 / "@文件路径"；0 成功，-1 失败
const char *fr_gl_disguise_error(void);       // 上次失败原因
const char *fr_gl_persona(void);              // 当前档案摘要
```

档案一生效，`glGetString(GL_VENDOR/RENDERER/VERSION/SHADING_LANGUAGE_VERSION/EXTENSIONS)`、`glGetStringi(GL_EXTENSIONS, i)`、
`glGetIntegerv(GL_MAJOR_VERSION/MINOR_VERSION/NUM_EXTENSIONS/CONTEXT_PROFILE_MASK)` 全部按新身份回答；
未知预设、不支持的 API（目前只有 `opengl`）、未知键、清单文件不存在都会被拒绝且不改动当前档案。

### 2. 多语言调用者（`samples/polyglot`）

同一个三角形，三种语言各自只通过标准 GL 入口加载 `libGL` 并校验像素 + 伪装档案：

```bash
bash samples/polyglot/run.sh
# =============== Python (ctypes) ===============     [通过] Python ctypes 调用者拿到了 FeatherRender 渲染的像素 … 0 项失败
# =============== Rust (dlopen FFI，零 crate) ====     [通过] Rust dlopen 调用者拿到了 FeatherRender 渲染的像素 … 0 项失败
# =============== Java (JDK 21 FFM) ============     [通过] Java (FFM) 调用者拿到了 FeatherRender 渲染的像素 … 0 项失败
# 多语言调用者：Python Rust Java；失败=0
```

### 3. 劫持程序渲染逻辑（运行时改字节码，`tools/hijack`）

面向已经写死 LWJGL 调用的 JVM 程序（MC 或任何用 LWJGL 的游戏），**不改源码、不重编译、不换 jar**：

- `tools/hijack/gen_hijack_bridge.py`：从 `gl.xml` 生成 `GLBridge.java`（715 条 `native` 方法，C ABI 风格签名）+ `fr_bridge_jni.c`
  （每条命令一个 JNI 导出，懒 `dlsym` 后转发到 `libGL`）。
- `agent/`：`-javaagent` 入口。`ClassRewriter` 只动常量池——把 `org/lwjgl/opengl/GL*` 上**桥里有同名同签名**的方法引用
  改指向 `GLBridge`；其余引用（未知签名、没实现的命令）原样保留，保持 **fail-open**（继续走原渲染库，不会把宿主带崩）。
- `demo/`：`org.lwjgl.opengl.GL11C/15C/20C/30C` 四个“只有 native 声明的替身” + 一个只 import 它们的 `Victim`。

```bash
bash tools/hijack/run.sh
# [通过] 未挂 agent 时 Victim 失败（UnsatisfiedLinkError: 'void org.lwjgl.opengl.GL11C.glViewport(int, int, int, int)'）
# [fr-hijack] 已挂载：运行时把 org.lwjgl.opengl.GL* 的调用重定向到 FeatherRender（不改源码、不改 jar、不需要真实 LWJGL）
# [fr-hijack] 重写 Victim：27 处调用 [GL11C, GL15C, GL20C, GL30C] → featherrender.hijack.GLBridge
# [通过] 被劫持的 Java 程序（未重编译、无真实 LWJGL）画出了 FeatherRender 的像素
# [通过] 被劫持的 Java 程序里 fr_gl_disguise("opengl-4.6") 同样生效（minor 5 → 6）
```

限制：替身签名按 JNI 桥的 C 风格写（`GLboolean→byte`、指针→`long`）；真实 LWJGL 的 `CharSequence…` / `FloatBuffer` 重载
需要在重写器里加一张签名映射表（签名对不上的调用现在会原样保留，不会误伤）。.NET IL 等其他字节码平台的改写同理可加。

## 假 GLFW：让原版 Minecraft 真正跑起来

上面那层假 `libGL` 只解决了「GL 调用」，但 LWJGL 还要通过 GLFW 建窗口、收输入、拿函数指针。本轮把这块也补上了——
`src/FeatherRender.Glfw/` 编译成一个**标准 GLFW 3.4 C ABI 的假 `libglfw.dylib`**，里面内置的正是 FeatherRender 的 GL 核心：

```bash
~/dotnet11x64/dotnet publish src/FeatherRender.Glfw/FeatherRender.Glfw.csproj -c Release -r osx-arm64
# → bin/Release/net10.0/osx-arm64/publish/libglfw.dylib（导出 127 个 glfw* + 全部 gl*）

# 用假 GLFW 覆盖 LWJGL 的 natives，启动原版 MC 1.21.8：
python3 tools/mc_launch/launch.py --width 640 --height 360 --backend headless --scale 1.0 \
    --seconds 12 --dump-dir artifacts/mc/frames --dump-frames 120,140 --disguise opengl-4.6
```

`tools/mc_launch/launch.py` 从版本 JSON 组 classpath、只解 arm64 的 LWJGL natives，用假库替换真 `libglfw.dylib`，
再加 `-Dorg.lwjgl.opengl.libname=<natives>/libglfw.dylib`（macOS 上 LWJGL 默认从系统 OpenGL.framework 加载 GL，
必须把 libname 指到假库，GL 调用与窗口/呈现才会共享同一份核心状态）。`--disguise` 走的是 `FR_RENDERER` 环境变量。

**结果**：原版 MC 标题界面完整渲染——全景立方体天空盒 + 「MINECRAFT / JAVA EDITION」徽标 + 随机 splash +
Singleplayer / Multiplayer / Minecraft Realms / Options / Quit Game 全部按钮文字、版本号与版权行；
`glfwTerminate` 时 stub 调用 **0 次**、进程退出码 **0**。`tests/GlfwHarness/run.sh` 用纯 C 宿主 `dlopen`
验证假 GLFW 的 22 项 GLFW 3 语义全部通过。

为让原版 MC 跑通，渲染核心补了几处真实 GL 语义（都是「补实现」而非 hack）：

| 修复 | 为什么必须 |
|---|---|
| `glDrawElementsBaseVertex` / `InstancedBaseVertex` | MC 的 GUI draw 用 baseVertex（4/8/392…），忽略它则三角形全指向 VBO 前几个顶点，图标错位 |
| `glBindBufferRange` 记录 UBO 的 offset/size | MC 用 ring buffer 分片绑 `DynamicTransforms` / `Projection` / `Fog`，丢 offset 则矩阵读到垃圾 |
| `GL_UNPACK_*` / `GL_PACK_*` 像素存储状态 | MC 上传字形图集时设了 `UNPACK_ROW_LENGTH` / `SKIP_PIXELS`，不按跨距/偏移读则字形 alpha 全错位、文字消失 |
| cube map / 深度纹理 / mipmap 各级 / 合法 TexParameter 放行 | MC 建全景天空盒、深度附件、字体 mipmap 时会用到，之前一律报 `GL_INVALID_*` |
| COPY_READ/WRITE 等 buffer target 绑定表 | MC 上传缓冲先绑 `GL_COPY_WRITE_BUFFER` 再 `glBufferData`，不记录则 `INVALID_OPERATION` |

调试期用 `FR_GL_DEBUG=1` 可让 `SetError` 与未知 `glEnable` cap 打到 stderr（默认关闭，去重后最多 64 条）。

### 交互后端：SDL2 software（零 OGL、跨平台、可点击）

早期用 macOS Cocoa（`objc_msgSend` + AppKit）做窗口呈现，但那是**单平台死路**，而且只显示、收不到键鼠——
看得见、点不动。现在换成 **SDL2 软件后端**（`src/FeatherRender.Glfw/GlfwSdl.cs`），三条硬约束一次满足：

| 约束 | 怎么做 |
|---|---|
| **不用一点 OGL** | `SDL_CreateWindow` 不带 `SDL_WINDOW_OPENGL`（根本不建 GL context）；renderer 强制 `SDL_RENDERER_SOFTWARE`（实测 `name=software`，无 ACCELERATED）。像素仍 100% 由 FeatherRender 软件光栅器生成，SDL 只负责把 RGBA 帧 `UpdateTexture` + `RenderCopy` blit 到窗口 |
| **跨平台** | SDL2 在 Win/Linux/macOS 都有；后端用 `NativeLibrary.TryLoad` 运行时按需加载，编译期零绑定。加载失败自动降级 headless，核心 `GL.dll` 依然零原生依赖 |
| **可交互** | SDL 键鼠/窗口事件翻译成标准 GLFW 回调（`InjectKey`/`InjectMouseButton`/`InjectCursorPos`/`InjectScroll`），MC 注册的回调被真正触发——标题界面按钮能点 |

```bash
# 可交互启动（默认后端 auto 就优先 sdl；显式 --backend sdl 亦可）
python3 tools/mc_launch/launch.py --backend sdl --width 960 --height 540 --scale 1.0 --timeout 900
# 无 SDL2 环境 / CI：headless 仍然可用
python3 tools/mc_launch/launch.py --backend headless --width 640 --height 360 --seconds 12
```

`tests/SdlInputHarness/run.sh` 用纯 C 宿主 `dlopen` 假库 + 系统 SDL2 的 `SDL_PushEvent` 推入键盘/鼠标/光标事件，
验证它们被翻译成 GLFW 回调（key=`GLFW_KEY_A`/action=PRESS、左键=button 0、光标回调均触发）。系统无 SDL2 时该测试自动跳过。

> 依赖边界：SDL2 是**可选宿主层**依赖，不是 FR 核心依赖。headless 后端、单元测试、`libGL` 冒充层全部不碰 SDL2。

## 路线图

- [ ] 真正的裁剪平面裁剪（现在 w ≤ 0 的三角形整片丢弃）
- [x] GLSL：`#moj_import` 预处理、自定义函数、`for/while`、常量/局部/全局数组、UBO、`discard`、三目与位运算（原版 1.21.8 的 88 个着色器全部通过编译、38 对程序全部链接成功）
- [ ] GLSL：结构体、`switch`、带参数的宏、`gl_FragDepth`、`flat` 插值
- [ ] 性能：从 AST 解释改到字节码 / 表达式编译（LINQ Expression 或 IL Emit），内循环用 `Vector128` 加速
- [ ] 纹理：线性过滤、mipmap；渲染：点/线图元、模板缓冲、MSAA
- [x] 窗口系统后端：SDL2 software 后端（零 OGL 呈现 + 键鼠交互，跨平台；headless 保留作无窗口/CI 后端）
- [ ] 其它呈现宿主：Blazor Canvas / 浏览器（把 `glReadPixels` 结果贴到 Web Canvas）
- [ ] 打包成 NuGet：`FeatherRender`
- [x] 冒充 OpenGL：GLSL 已能编译全部原版着色器；导出面已扩到 GL 4.5 core + KHR_debug（DSA / UBO std140 回填 / sync / PBO / debug 回调），MC 的 113 个 GL 入口全部适配
- [x] 不止 MC：渲染器伪装档案（`GL.Disguise` / `fr_gl_disguise` / `FR_RENDERER`）+ 多语言调用者（Python / Rust / Java）+ JVM 字节码劫持（`-javaagent`）
- [ ] 劫持补齐：LWJGL 真实签名映射表（`CharSequence…` / `FloatBuffer` 重载）、.NET IL 改写
- [x] 冒充 OpenGL 下一步：假 GLFW（窗口 / 输入 / 上下文）与画面呈现 → 原版 MC 1.21.8 标题界面完整渲染、stub 0、退出码 0

## 与 Byta 的关系

[Byta](https://github.com/Hub-Game-develop/Byta) 是上一代方案——对系统 / 内置 Mesa 的 C 实现做零开销封装，已弃用并归档。FeatherRender 走的是另一条路：**不借别人的 OpenGL，自己写一个。**

## 许可

MIT © 2026 Hub-code-develop
