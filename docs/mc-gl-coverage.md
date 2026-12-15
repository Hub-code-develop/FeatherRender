# Minecraft ↔ FeatherRender OpenGL 覆盖度清单

- 客户端 jar：`1.21.8.jar`
- 扫描客户端 jar 内 9485 个 class 的常量池（原版客户端为混淆包名，全量扫描）
- MC 引用到的 LWJGL `org.lwjgl.opengl.*` 方法：**113 个不同方法名**（126 处引用），映射为 **113 个 GL C 入口**
- FeatherRender.Native（libGL）当前导出 GL 4.5 core + KHR_debug 命令 715 条：其中**已适配 192**、stub 523
- MC 用到的入口里：已适配 **113** / stub 0 / 未导出缺失 **0**

## 1. MC 实际调用的 GL 入口

| 状态 | C 函数 | LWJGL 方法 | 引用次数 |
|---|---|---|---|
| 已适配 | `glBindTexture` | `glBindTexture` | 4 |
| 已适配 | `glEnable` | `glEnable` | 3 |
| 已适配 | `glGetIntegerv` | `glGetInteger` | 3 |
| 已适配 | `glBufferData` | `glBufferData` | 2 |
| 已适配 | `glBufferStorage` | `glBufferStorage` | 2 |
| 已适配 | `glGetUniformBlockIndex` | `glGetUniformBlockIndex` | 2 |
| 已适配 | `glNamedBufferData` | `glNamedBufferData` | 2 |
| 已适配 | `glNamedBufferStorage` | `glNamedBufferStorage` | 2 |
| 已适配 | `glTexSubImage2D` | `glTexSubImage2D` | 2 |
| 已适配 | `glActiveTexture` | `glActiveTexture` | 1 |
| 已适配 | `glAttachShader` | `glAttachShader` | 1 |
| 已适配 | `glBeginQuery` | `glBeginQuery` | 1 |
| 已适配 | `glBindAttribLocation` | `glBindAttribLocation` | 1 |
| 已适配 | `glBindBuffer` | `glBindBuffer` | 1 |
| 已适配 | `glBindBufferRange` | `glBindBufferRange` | 1 |
| 已适配 | `glBindFramebuffer` | `glBindFramebuffer` | 1 |
| 已适配 | `glBindVertexArray` | `glBindVertexArray` | 1 |
| 已适配 | `glBindVertexBuffer` | `glBindVertexBuffer` | 1 |
| 已适配 | `glBlendFuncSeparate` | `glBlendFuncSeparate` | 1 |
| 已适配 | `glBlitFramebuffer` | `glBlitFramebuffer` | 1 |
| 已适配 | `glBlitNamedFramebuffer` | `glBlitNamedFramebuffer` | 1 |
| 已适配 | `glBufferSubData` | `glBufferSubData` | 1 |
| 已适配 | `glClear` | `glClear` | 1 |
| 已适配 | `glClearColor` | `glClearColor` | 1 |
| 已适配 | `glClearDepth` | `glClearDepth` | 1 |
| 已适配 | `glClientWaitSync` | `glClientWaitSync` | 1 |
| 已适配 | `glColorMask` | `glColorMask` | 1 |
| 已适配 | `glCompileShader` | `glCompileShader` | 1 |
| 已适配 | `glCopyBufferSubData` | `glCopyBufferSubData` | 1 |
| 已适配 | `glCopyNamedBufferSubData` | `glCopyNamedBufferSubData` | 1 |
| 已适配 | `glCreateBuffers` | `glCreateBuffers` | 1 |
| 已适配 | `glCreateFramebuffers` | `glCreateFramebuffers` | 1 |
| 已适配 | `glCreateProgram` | `glCreateProgram` | 1 |
| 已适配 | `glCreateShader` | `glCreateShader` | 1 |
| 已适配 | `glDebugMessageCallback` | `glDebugMessageCallback` | 1 |
| 已适配 | `glDebugMessageCallbackARB` | `glDebugMessageCallbackARB` | 1 |
| 已适配 | `glDebugMessageControl` | `glDebugMessageControl` | 1 |
| 已适配 | `glDebugMessageControlARB` | `glDebugMessageControlARB` | 1 |
| 已适配 | `glDeleteBuffers` | `glDeleteBuffers` | 1 |
| 已适配 | `glDeleteFramebuffers` | `glDeleteFramebuffers` | 1 |
| 已适配 | `glDeleteProgram` | `glDeleteProgram` | 1 |
| 已适配 | `glDeleteQueries` | `glDeleteQueries` | 1 |
| 已适配 | `glDeleteShader` | `glDeleteShader` | 1 |
| 已适配 | `glDeleteSync` | `glDeleteSync` | 1 |
| 已适配 | `glDeleteTextures` | `glDeleteTextures` | 1 |
| 已适配 | `glDepthFunc` | `glDepthFunc` | 1 |
| 已适配 | `glDepthMask` | `glDepthMask` | 1 |
| 已适配 | `glDisable` | `glDisable` | 1 |
| 已适配 | `glDrawArrays` | `glDrawArrays` | 1 |
| 已适配 | `glDrawArraysInstanced` | `glDrawArraysInstanced` | 1 |
| 已适配 | `glDrawBuffer` | `glDrawBuffer` | 1 |
| 已适配 | `glDrawElements` | `glDrawElements` | 1 |
| 已适配 | `glDrawElementsBaseVertex` | `glDrawElementsBaseVertex` | 1 |
| 已适配 | `glDrawElementsInstanced` | `glDrawElementsInstanced` | 1 |
| 已适配 | `glDrawElementsInstancedBaseVertex` | `glDrawElementsInstancedBaseVertex` | 1 |
| 已适配 | `glEnableVertexAttribArray` | `glEnableVertexAttribArray` | 1 |
| 已适配 | `glEndQuery` | `glEndQuery` | 1 |
| 已适配 | `glFenceSync` | `glFenceSync` | 1 |
| 已适配 | `glFlushMappedBufferRange` | `glFlushMappedBufferRange` | 1 |
| 已适配 | `glFlushMappedNamedBufferRange` | `glFlushMappedNamedBufferRange` | 1 |
| 已适配 | `glFramebufferTexture2D` | `glFramebufferTexture2D` | 1 |
| 已适配 | `glGenBuffers` | `glGenBuffers` | 1 |
| 已适配 | `glGenFramebuffers` | `glGenFramebuffers` | 1 |
| 已适配 | `glGenQueries` | `glGenQueries` | 1 |
| 已适配 | `glGenTextures` | `glGenTextures` | 1 |
| 已适配 | `glGenVertexArrays` | `glGenVertexArrays` | 1 |
| 已适配 | `glGetActiveUniformBlockName` | `glGetActiveUniformBlockName` | 1 |
| 已适配 | `glGetError` | `glGetError` | 1 |
| 已适配 | `glGetProgramInfoLog` | `glGetProgramInfoLog` | 1 |
| 已适配 | `glGetProgramiv` | `glGetProgrami` | 1 |
| 已适配 | `glGetQueryObjecti64v` | `glGetQueryObjecti64` | 1 |
| 已适配 | `glGetQueryObjectiv` | `glGetQueryObjecti` | 1 |
| 已适配 | `glGetShaderInfoLog` | `glGetShaderInfoLog` | 1 |
| 已适配 | `glGetShaderiv` | `glGetShaderi` | 1 |
| 已适配 | `glGetString` | `glGetString` | 1 |
| 已适配 | `glGetTexLevelParameteriv` | `glGetTexLevelParameteri` | 1 |
| 已适配 | `glGetUniformLocation` | `glGetUniformLocation` | 1 |
| 已适配 | `glLabelObjectEXT` | `glLabelObjectEXT` | 1 |
| 已适配 | `glLinkProgram` | `glLinkProgram` | 1 |
| 已适配 | `glLogicOp` | `glLogicOp` | 1 |
| 已适配 | `glMapBufferRange` | `glMapBufferRange` | 1 |
| 已适配 | `glMapNamedBufferRange` | `glMapNamedBufferRange` | 1 |
| 已适配 | `glNamedBufferSubData` | `glNamedBufferSubData` | 1 |
| 已适配 | `glNamedFramebufferTexture` | `glNamedFramebufferTexture` | 1 |
| 已适配 | `glObjectLabel` | `glObjectLabel` | 1 |
| 已适配 | `glPixelStorei` | `glPixelStorei` | 1 |
| 已适配 | `glPolygonMode` | `glPolygonMode` | 1 |
| 已适配 | `glPolygonOffset` | `glPolygonOffset` | 1 |
| 已适配 | `glPopDebugGroup` | `glPopDebugGroup` | 1 |
| 已适配 | `glPushDebugGroup` | `glPushDebugGroup` | 1 |
| 已适配 | `glReadPixels` | `glReadPixels` | 1 |
| 已适配 | `glScissor` | `glScissor` | 1 |
| 已适配 | `glTexBuffer` | `glTexBuffer` | 1 |
| 已适配 | `glTexImage2D` | `glTexImage2D` | 1 |
| 已适配 | `glTexParameteri` | `glTexParameteri` | 1 |
| 已适配 | `glUniform1fv` | `glUniform1fv` | 1 |
| 已适配 | `glUniform1i` | `glUniform1i` | 1 |
| 已适配 | `glUniform1iv` | `glUniform1iv` | 1 |
| 已适配 | `glUniform2fv` | `glUniform2fv` | 1 |
| 已适配 | `glUniform3fv` | `glUniform3fv` | 1 |
| 已适配 | `glUniform3iv` | `glUniform3iv` | 1 |
| 已适配 | `glUniform4fv` | `glUniform4fv` | 1 |
| 已适配 | `glUniformBlockBinding` | `glUniformBlockBinding` | 1 |
| 已适配 | `glUniformMatrix4fv` | `glUniformMatrix4fv` | 1 |
| 已适配 | `glUnmapBuffer` | `glUnmapBuffer` | 1 |
| 已适配 | `glUnmapNamedBuffer` | `glUnmapNamedBuffer` | 1 |
| 已适配 | `glUseProgram` | `glUseProgram` | 1 |
| 已适配 | `glVertexAttribBinding` | `glVertexAttribBinding` | 1 |
| 已适配 | `glVertexAttribFormat` | `glVertexAttribFormat` | 1 |
| 已适配 | `glVertexAttribIFormat` | `glVertexAttribIFormat` | 1 |
| 已适配 | `glVertexAttribIPointer` | `glVertexAttribIPointer` | 1 |
| 已适配 | `glVertexAttribPointer` | `glVertexAttribPointer` | 1 |
| 已适配 | `glViewport` | `glViewport` | 1 |

## 2. 原版着色器（`assets/minecraft/shaders`）用到的 GLSL 特性

共 94 个文件，其中 GLSL 源码 94 个。Phase 2 已把 GLSL 前端扩到能编译 / 链接原版 MC 的全部着色器：

| GLSL 特性 | 出现次数 | FeatherRender 现状 |
|---|---|---|
| #version 指令 | 94 | 跳过该行（支持） |
| #moj_import（MC 自己的 include 预处理器） | 149 | 支持（Phase 2 预处理，含 #include） |
| #define 宏 | 3 | 支持（对象式 #define/#undef 与 #ifdef/#if…） |
| 非 main 的自定义函数 | 14 | 支持 |
| for 循环 | 4 | 支持 |
| while 循环 | 1 | 支持 |
| 数组声明 / 索引 | 5 | 支持 |
| 结构体 struct | 0 | 出现 0 次（未实现） |
| uniform 块（UBO） | 30 | 支持，std140 布局回填（Phase 3） |
| discard | 21 | 支持 |
| 整型顶点属性（ivec2/ivec3/ivec4） | 12 | 支持（ivec 类型 + glVertexAttribIPointer） |
| sampler2D 采样 | 51 | 支持 texture() / texelFetch() |
| gl_FragDepth 写入 | 0 | 出现 0 次（未实现） |
| 多个颜色输出（MRT） | 37 | 编译接受；渲染取第一路输出 |

## 3. 阶段进展

- **Phase 1（已完成）**：`src/FeatherRender.Native` 把 GL 3.3 core 的 374 条命令按 C ABI 导出为 `libGL.dylib`，
  `tests/McGlHarness` 用纯 C + dlopen 验证渲染与像素回读。
- **Phase 2（已完成）**：GLSL 前端补齐 `#moj_import`、函数、UBO、数组、循环、`discard`，
  原版 MC 的 88 个着色器文件（core 73 / post 15）全部编译、配对链接全部通过。
- **Phase 3（已完成）**：导出面扩到 **GL 4.5 core + KHR_debug**（715 条命令，手写适配 192 条）；
  补齐 DSA 命名对象、buffer storage / PBO 映射、UBO std140 回填、顶点 attrib binding、blit、sync、query
  与 KHR_debug 回调 / debug group / 对象标签。MC 引用的 113 个 GL 入口已**全部适配**（缺失 0 / stub 0）。
- **下一步**：假 GLFW（窗口 / 输入 / 上下文）与画面呈现，尝试启动原版 MC。
