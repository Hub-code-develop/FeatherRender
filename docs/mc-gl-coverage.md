# Minecraft ↔ FeatherRender OpenGL 覆盖度清单（Phase 0）

- 客户端 jar：`1.21.8.jar`
- 扫描客户端 jar 内 9485 个 class 的常量池（原版客户端为混淆包名，全量扫描）
- MC 引用到的 LWJGL `org.lwjgl.opengl.*` 方法：**113 个不同方法名**（126 处引用），映射为 **113 个 GL C 入口**
- FeatherRender.Native（libGL）当前导出 GL 3.3 core 命令 374 条：其中**已适配 102**、stub 272
- MC 用到的入口里：已适配 **64** / stub 25 / 未导出缺失 **24**

## 1. MC 实际调用的 GL 入口

| 状态 | C 函数 | LWJGL 方法 | 引用次数 |
|---|---|---|---|
| 缺失 | `glBufferStorage` | `glBufferStorage` | 2 |
| 缺失 | `glNamedBufferData` | `glNamedBufferData` | 2 |
| 缺失 | `glNamedBufferStorage` | `glNamedBufferStorage` | 2 |
| 缺失 | `glBindVertexBuffer` | `glBindVertexBuffer` | 1 |
| 缺失 | `glBlitNamedFramebuffer` | `glBlitNamedFramebuffer` | 1 |
| 缺失 | `glCopyNamedBufferSubData` | `glCopyNamedBufferSubData` | 1 |
| 缺失 | `glCreateBuffers` | `glCreateBuffers` | 1 |
| 缺失 | `glCreateFramebuffers` | `glCreateFramebuffers` | 1 |
| 缺失 | `glDebugMessageCallback` | `glDebugMessageCallback` | 1 |
| 缺失 | `glDebugMessageCallbackARB` | `glDebugMessageCallbackARB` | 1 |
| 缺失 | `glDebugMessageControl` | `glDebugMessageControl` | 1 |
| 缺失 | `glDebugMessageControlARB` | `glDebugMessageControlARB` | 1 |
| 缺失 | `glFlushMappedNamedBufferRange` | `glFlushMappedNamedBufferRange` | 1 |
| 缺失 | `glLabelObjectEXT` | `glLabelObjectEXT` | 1 |
| 缺失 | `glMapNamedBufferRange` | `glMapNamedBufferRange` | 1 |
| 缺失 | `glNamedBufferSubData` | `glNamedBufferSubData` | 1 |
| 缺失 | `glNamedFramebufferTexture` | `glNamedFramebufferTexture` | 1 |
| 缺失 | `glObjectLabel` | `glObjectLabel` | 1 |
| 缺失 | `glPopDebugGroup` | `glPopDebugGroup` | 1 |
| 缺失 | `glPushDebugGroup` | `glPushDebugGroup` | 1 |
| 缺失 | `glUnmapNamedBuffer` | `glUnmapNamedBuffer` | 1 |
| 缺失 | `glVertexAttribBinding` | `glVertexAttribBinding` | 1 |
| 缺失 | `glVertexAttribFormat` | `glVertexAttribFormat` | 1 |
| 缺失 | `glVertexAttribIFormat` | `glVertexAttribIFormat` | 1 |
| stub | `glGetUniformBlockIndex` | `glGetUniformBlockIndex` | 2 |
| stub | `glBeginQuery` | `glBeginQuery` | 1 |
| stub | `glBindBufferRange` | `glBindBufferRange` | 1 |
| stub | `glBlitFramebuffer` | `glBlitFramebuffer` | 1 |
| stub | `glClientWaitSync` | `glClientWaitSync` | 1 |
| stub | `glDeleteQueries` | `glDeleteQueries` | 1 |
| stub | `glDeleteSync` | `glDeleteSync` | 1 |
| stub | `glDrawBuffer` | `glDrawBuffer` | 1 |
| stub | `glDrawElementsBaseVertex` | `glDrawElementsBaseVertex` | 1 |
| stub | `glDrawElementsInstancedBaseVertex` | `glDrawElementsInstancedBaseVertex` | 1 |
| stub | `glEndQuery` | `glEndQuery` | 1 |
| stub | `glFenceSync` | `glFenceSync` | 1 |
| stub | `glFlushMappedBufferRange` | `glFlushMappedBufferRange` | 1 |
| stub | `glGenQueries` | `glGenQueries` | 1 |
| stub | `glGetActiveUniformBlockName` | `glGetActiveUniformBlockName` | 1 |
| stub | `glGetQueryObjecti64v` | `glGetQueryObjecti64` | 1 |
| stub | `glGetQueryObjectiv` | `glGetQueryObjecti` | 1 |
| stub | `glGetTexLevelParameteriv` | `glGetTexLevelParameteri` | 1 |
| stub | `glLogicOp` | `glLogicOp` | 1 |
| stub | `glMapBufferRange` | `glMapBufferRange` | 1 |
| stub | `glPolygonMode` | `glPolygonMode` | 1 |
| stub | `glPolygonOffset` | `glPolygonOffset` | 1 |
| stub | `glTexBuffer` | `glTexBuffer` | 1 |
| stub | `glUniformBlockBinding` | `glUniformBlockBinding` | 1 |
| stub | `glUnmapBuffer` | `glUnmapBuffer` | 1 |
| 已适配 | `glBindTexture` | `glBindTexture` | 4 |
| 已适配 | `glEnable` | `glEnable` | 3 |
| 已适配 | `glGetIntegerv` | `glGetInteger` | 3 |
| 已适配 | `glBufferData` | `glBufferData` | 2 |
| 已适配 | `glTexSubImage2D` | `glTexSubImage2D` | 2 |
| 已适配 | `glActiveTexture` | `glActiveTexture` | 1 |
| 已适配 | `glAttachShader` | `glAttachShader` | 1 |
| 已适配 | `glBindAttribLocation` | `glBindAttribLocation` | 1 |
| 已适配 | `glBindBuffer` | `glBindBuffer` | 1 |
| 已适配 | `glBindFramebuffer` | `glBindFramebuffer` | 1 |
| 已适配 | `glBindVertexArray` | `glBindVertexArray` | 1 |
| 已适配 | `glBlendFuncSeparate` | `glBlendFuncSeparate` | 1 |
| 已适配 | `glBufferSubData` | `glBufferSubData` | 1 |
| 已适配 | `glClear` | `glClear` | 1 |
| 已适配 | `glClearColor` | `glClearColor` | 1 |
| 已适配 | `glClearDepth` | `glClearDepth` | 1 |
| 已适配 | `glColorMask` | `glColorMask` | 1 |
| 已适配 | `glCompileShader` | `glCompileShader` | 1 |
| 已适配 | `glCopyBufferSubData` | `glCopyBufferSubData` | 1 |
| 已适配 | `glCreateProgram` | `glCreateProgram` | 1 |
| 已适配 | `glCreateShader` | `glCreateShader` | 1 |
| 已适配 | `glDeleteBuffers` | `glDeleteBuffers` | 1 |
| 已适配 | `glDeleteFramebuffers` | `glDeleteFramebuffers` | 1 |
| 已适配 | `glDeleteProgram` | `glDeleteProgram` | 1 |
| 已适配 | `glDeleteShader` | `glDeleteShader` | 1 |
| 已适配 | `glDeleteTextures` | `glDeleteTextures` | 1 |
| 已适配 | `glDepthFunc` | `glDepthFunc` | 1 |
| 已适配 | `glDepthMask` | `glDepthMask` | 1 |
| 已适配 | `glDisable` | `glDisable` | 1 |
| 已适配 | `glDrawArrays` | `glDrawArrays` | 1 |
| 已适配 | `glDrawArraysInstanced` | `glDrawArraysInstanced` | 1 |
| 已适配 | `glDrawElements` | `glDrawElements` | 1 |
| 已适配 | `glDrawElementsInstanced` | `glDrawElementsInstanced` | 1 |
| 已适配 | `glEnableVertexAttribArray` | `glEnableVertexAttribArray` | 1 |
| 已适配 | `glFramebufferTexture2D` | `glFramebufferTexture2D` | 1 |
| 已适配 | `glGenBuffers` | `glGenBuffers` | 1 |
| 已适配 | `glGenFramebuffers` | `glGenFramebuffers` | 1 |
| 已适配 | `glGenTextures` | `glGenTextures` | 1 |
| 已适配 | `glGenVertexArrays` | `glGenVertexArrays` | 1 |
| 已适配 | `glGetError` | `glGetError` | 1 |
| 已适配 | `glGetProgramInfoLog` | `glGetProgramInfoLog` | 1 |
| 已适配 | `glGetProgramiv` | `glGetProgrami` | 1 |
| 已适配 | `glGetShaderInfoLog` | `glGetShaderInfoLog` | 1 |
| 已适配 | `glGetShaderiv` | `glGetShaderi` | 1 |
| 已适配 | `glGetString` | `glGetString` | 1 |
| 已适配 | `glGetUniformLocation` | `glGetUniformLocation` | 1 |
| 已适配 | `glLinkProgram` | `glLinkProgram` | 1 |
| 已适配 | `glPixelStorei` | `glPixelStorei` | 1 |
| 已适配 | `glReadPixels` | `glReadPixels` | 1 |
| 已适配 | `glScissor` | `glScissor` | 1 |
| 已适配 | `glTexImage2D` | `glTexImage2D` | 1 |
| 已适配 | `glTexParameteri` | `glTexParameteri` | 1 |
| 已适配 | `glUniform1fv` | `glUniform1fv` | 1 |
| 已适配 | `glUniform1i` | `glUniform1i` | 1 |
| 已适配 | `glUniform1iv` | `glUniform1iv` | 1 |
| 已适配 | `glUniform2fv` | `glUniform2fv` | 1 |
| 已适配 | `glUniform3fv` | `glUniform3fv` | 1 |
| 已适配 | `glUniform3iv` | `glUniform3iv` | 1 |
| 已适配 | `glUniform4fv` | `glUniform4fv` | 1 |
| 已适配 | `glUniformMatrix4fv` | `glUniformMatrix4fv` | 1 |
| 已适配 | `glUseProgram` | `glUseProgram` | 1 |
| 已适配 | `glVertexAttribIPointer` | `glVertexAttribIPointer` | 1 |
| 已适配 | `glVertexAttribPointer` | `glVertexAttribPointer` | 1 |
| 已适配 | `glViewport` | `glViewport` | 1 |

## 2. 原版着色器（`assets/minecraft/shaders`）用到的 GLSL 特性

共 94 个文件，其中 GLSL 源码 94 个。FeatherRender 当前解析器**全部不支持**以下前 6 项之外的多数特性：

| GLSL 特性 | 出现次数 | FeatherRender 现状 |
|---|---|---|
| #version 指令 | 94 | 跳过该行（支持） |
| #moj_import（MC 自己的 include 预处理器） | 149 | 不支持（需在 MC 预处理后或自行实现） |
| #define 宏 | 3 | 不支持 |
| 非 main 的自定义函数 | 14 | 不支持 |
| for 循环 | 4 | 不支持 |
| while 循环 | 1 | 不支持 |
| 数组声明 / 索引 | 5 | 不支持 |
| 结构体 struct | 0 | 不支持 |
| uniform 块（UBO） | 30 | 不支持 |
| discard | 21 | 不支持 |
| 整型顶点属性（ivec2/ivec3/ivec4） | 12 | 部分（ivec 类型存在） |
| sampler2D 采样 | 51 | 支持 texture() |
| gl_FragDepth 写入 | 0 | 不支持 |
| 多个颜色输出（MRT） | 37 | 不支持 |

## 3. 结论 / 下一步

- Phase 1（已完成原型）：`src/FeatherRender.Native` 把 GL 3.3 core 的 374 条命令全部按 C ABI 导出为 `libGL.dylib`，
  102 条转发到 FeatherRender 已有实现，其余走 stub 并记录。`tests/McGlHarness` 用纯 C + dlopen 验证通过。
- 真正跑 MC 前必须补：上表「缺失 / stub」里 MC 启动会用到的 GL 入口（FBO 相关、`glBlitFramebuffer`、`glMapBufferRange`、
  `glFenceSync`、`glGetString` 的扩展列表、`glGetIntegerv` 更多查询项、`glPolygonOffset`、`glScissor` 等），以及第 2 节全部 GLSL 特性。
