#!/usr/bin/env python3
"""Phase 0 —— 扫描原版 Minecraft 客户端 jar，摸清“让 FeatherRender 冒充 OpenGL”到底要多少东西。

产出三份清单（默认写到 docs/mc-gl-coverage.md）：
  1. 方块着色器之外，MC 代码里实际引用到的 LWJGL OpenGL 方法（解析 class 常量池里的 Methodref），
     映射回标准 C 函数名，并与 FeatherRender.Native 当前导出表（gl_exports.txt）对比：已适配 / stub / 缺失。
  2. assets/minecraft/shaders 里用到的 GLSL 特性（FeatherRender 解析器必须补齐的清单）。
  3. LWJGL 入口类分布。

用法：
    python3 tools/mc_manifest.py --jar ~/.minecraftx/versions/1.21.8/1.21.8.jar \
        --exports src/FeatherRender.Native/Generated/gl_exports.txt --out docs/mc-gl-coverage.md
"""
from __future__ import annotations

import argparse
import collections
import os
import re
import struct
import sys
import zipfile

# LWJGL 的 Java 便捷方法名 -> 对应的标准 GL C 函数名（一个或多个候选）
SPECIAL = {
    "glGetInteger": ["glGetIntegerv"], "glGetFloat": ["glGetFloatv"], "glGetBoolean": ["glGetBooleanv"],
    "glGetDouble": ["glGetDoublev"], "glGetString": ["glGetString"], "glGetPointer": ["glGetPointerv"],
    "glGetShaderi": ["glGetShaderiv"], "glGetProgrami": ["glGetProgramiv"],
    "glGetTexLevelParameteri": ["glGetTexLevelParameteriv"], "glGetTexParameteri": ["glGetTexParameteriv"],
    "glGetBufferParameteri": ["glGetBufferParameteriv"], "glGetRenderbufferParameteri": ["glGetRenderbufferParameteriv"],
    "glGetFramebufferAttachmentParameteri": ["glGetFramebufferAttachmentParameteriv"],
    "glGetVertexAttribi": ["glGetVertexAttribiv"], "glGetVertexAttribPointer": ["glGetVertexAttribPointerv"],
    "glGetUniformi": ["glGetUniformiv"], "glGetUniformf": ["glGetUniformfv"],
    "glGetQueryi": ["glGetQueryiv"], "glGetQueryObjecti": ["glGetQueryObjectiv"],
    "glGetQueryObjectui": ["glGetQueryObjectuiv"], "glGetSynciv": ["glGetSynciv"],
    "glIs": ["glIsEnabled"],
}
# LWJGL 用 Java 重载把 glUniform1f / glUniform1i / glUniform1fv 合并成 glUniform1(...)
UNIFORM_OVERLOADS = {
    "glUniform1": ["glUniform1f", "glUniform1i", "glUniform1fv", "glUniform1iv"],
    "glUniform2": ["glUniform2f", "glUniform2i", "glUniform2fv", "glUniform2iv"],
    "glUniform3": ["glUniform3f", "glUniform3i", "glUniform3fv", "glUniform3iv"],
    "glUniform4": ["glUniform4f", "glUniform4i", "glUniform4fv", "glUniform4iv"],
}


def candidates(lwjgl_name: str) -> list[str]:
    if lwjgl_name in SPECIAL:
        return SPECIAL[lwjgl_name]
    if lwjgl_name in UNIFORM_OVERLOADS:
        return UNIFORM_OVERLOADS[lwjgl_name]
    return [lwjgl_name, lwjgl_name + "v"]


def scan_classes(jar: zipfile.ZipFile):
    """返回 (方法引用 Counter{(lwjgl类, 方法名)}, 类名集合)。"""
    refs = collections.Counter()
    classes = 0
    for name in jar.namelist():
        if not name.endswith(".class"):
            continue
        # 原版客户端 jar 里游戏类大多是混淆后的默认包名（fui.class 之类），所以全量扫描
        if name.startswith(("org/lwjgl/", "org/apache/", "com/google/", "io/netty/", "it/unimi/", "org/slf4j/")):
            continue
        data = jar.read(name)
        if len(data) < 10 or data[:4] != b"\xca\xfe\xba\xbe":
            continue
        classes += 1
        pos = 8
        (cp_count,) = struct.unpack_from(">H", data, pos)
        pos += 2
        utf8: dict[int, str] = {}
        cls: dict[int, int] = {}
        nat: dict[int, int] = {}
        refs_raw: list[tuple[int, int]] = []
        i = 1
        try:
            while i < cp_count:
                tag = data[pos]
                pos += 1
                if tag == 1:
                    (ln,) = struct.unpack_from(">H", data, pos)
                    utf8[i] = data[pos + 2:pos + 2 + ln].decode("utf-8", "replace")
                    pos += 2 + ln
                elif tag in (3, 4):
                    pos += 4
                elif tag in (5, 6):
                    pos += 8
                    i += 1
                elif tag in (7, 8, 16, 19, 20):
                    (idx,) = struct.unpack_from(">H", data, pos)
                    if tag == 7:
                        cls[i] = idx
                    pos += 2
                elif tag in (9, 10, 11):
                    a, b = struct.unpack_from(">HH", data, pos)
                    if tag in (10, 11):
                        refs_raw.append((a, b))
                    pos += 4
                elif tag == 12:
                    a, b = struct.unpack_from(">HH", data, pos)
                    nat[i] = a  # name_index（b 是 descriptor_index）
                    pos += 4
                elif tag == 15:
                    pos += 3
                elif tag in (17, 18):
                    pos += 4
                else:
                    break
                i += 1
        except struct.error:
            continue
        for a, b in refs_raw:
            cidx = cls.get(a)
            nidx = nat.get(b)
            if cidx is None or nidx is None:
                continue
            cname = utf8.get(cidx, "")
            mname = utf8.get(nidx, "")
            if cname.startswith("org/lwjgl/opengl/") and mname.startswith("gl"):
                refs[(cname.rsplit("/", 1)[1], mname)] += 1
    return refs, classes


SHADER_FEATURES = [
    ("#version 指令", r"^#version\b", True),
    ("#moj_import（MC 自己的 include 预处理器）", r"#moj_import\b", True),
    ("#define 宏", r"^\s*#define\b", False),
    ("非 main 的自定义函数", r"^(?:void|int|float|bool|vec[234]|ivec[234]|mat[234]|u?vec[234])\s+(?!main\b)\w+\s*\([^;]*\)\s*\{", False),
    ("for 循环", r"\bfor\s*\(", False),
    ("while 循环", r"\bwhile\s*\(", False),
    ("数组声明 / 索引", r"\b\w+\s+\w+\s*\[[^\]]*\]", False),
    ("结构体 struct", r"\bstruct\s+\w+", False),
    ("uniform 块（UBO）", r"\buniform\s+\w+\s*\{", False),
    ("discard", r"\bdiscard\b", False),
    ("整型顶点属性（ivec2/ivec3/ivec4）", r"\bin\s+ivec[234]\b", False),
    ("sampler2D 采样", r"\btexture\s*\(", False),
    ("gl_FragDepth 写入", r"\bgl_FragDepth\b", False),
    ("多个颜色输出（MRT）", r"^\s*out\s+vec4\b.*\n(?:.*\n)*?^\s*out\s+vec4\b", False),
]


def scan_shaders(jar: zipfile.ZipFile):
    files = [n for n in jar.namelist() if n.startswith("assets/minecraft/shaders/") and n.endswith((".vsh", ".fsh", ".glsl", ".json"))]
    glsl = [n for n in files if n.endswith((".vsh", ".fsh", ".glsl"))]
    text = ""
    for n in glsl:
        text += jar.read(n).decode("utf-8", "ignore") + "\n"
    counts = {}
    for label, pat, _ in SHADER_FEATURES:
        counts[label] = len(re.findall(pat, text, re.M))
    return len(files), len(glsl), counts


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--jar", required=True)
    ap.add_argument("--exports", required=True)
    ap.add_argument("--out", required=True)
    args = ap.parse_args()

    exports: dict[str, str] = {}
    for line in open(args.exports, encoding="utf-8"):
        name, state, _ = line.rstrip("\n").split("\t")
        exports[name] = state

    with zipfile.ZipFile(os.path.expanduser(args.jar)) as jar:
        refs, nclasses = scan_classes(jar)
        nfiles, nglsl, feat = scan_shaders(jar)

    by_method = collections.Counter()
    for (cls, m), c in refs.items():
        by_method[m] += c

    # 每个 LWJGL 方法 -> 候选 C 函数，取最好的那个状态
    rows = []
    for m, cnt in sorted(by_method.items()):
        cands = candidates(m)
        states = []
        for cand in cands:
            if cand in exports:
                states.append((cand, exports[cand]))
        if not states:
            status = "缺失"
            pick = cands[0]
        elif any(s == "impl" for _, s in states):
            status = "已适配"
            pick = next(c for c, s in states if s == "impl")
        else:
            status = "stub"
            pick = states[0][0]
        rows.append((pick, m, status, cnt))

    # 导出表里没被 MC 直接引用的（GL 3.3 core 其余部分 / 间接使用）
    referenced = {r[0] for r in rows} | {c for r in rows for c in candidates(r[1])}
    impl_n = sum(1 for s in exports.values() if s == "impl")
    stub_n = sum(1 for s in exports.values() if s == "stub")
    used_impl = sum(1 for r in rows if r[2] == "已适配")
    used_stub = sum(1 for r in rows if r[2] == "stub")
    used_missing = sum(1 for r in rows if r[2] == "缺失")

    out = []
    w = out.append
    w("# Minecraft ↔ FeatherRender OpenGL 覆盖度清单（Phase 0）")
    w("")
    w(f"- 客户端 jar：`{os.path.basename(args.jar)}`")
    w(f"- 扫描客户端 jar 内 {nclasses} 个 class 的常量池（原版客户端为混淆包名，全量扫描）")
    w(f"- MC 引用到的 LWJGL `org.lwjgl.opengl.*` 方法：**{len(by_method)} 个不同方法名**（{sum(by_method.values())} 处引用），映射为 **{len(rows)} 个 GL C 入口**")
    w(f"- FeatherRender.Native（libGL）当前导出 GL 3.3 core 命令 {len(exports)} 条：其中**已适配 {impl_n}**、stub {stub_n}")
    w(f"- MC 用到的入口里：已适配 **{used_impl}** / stub {used_stub} / 未导出缺失 **{used_missing}**")
    w("")
    w("## 1. MC 实际调用的 GL 入口")
    w("")
    w("| 状态 | C 函数 | LWJGL 方法 | 引用次数 |")
    w("|---|---|---|---|")
    order = {"缺失": 0, "stub": 1, "已适配": 2}
    for pick, m, status, cnt in sorted(rows, key=lambda r: (order[r[2]], -r[3], r[0])):
        w(f"| {status} | `{pick}` | `{m}` | {cnt} |")
    w("")
    w("## 2. 原版着色器（`assets/minecraft/shaders`）用到的 GLSL 特性")
    w("")
    w(f"共 {nfiles} 个文件，其中 GLSL 源码 {nglsl} 个。FeatherRender 当前解析器**全部不支持**以下前 6 项之外的多数特性：")
    w("")
    w("| GLSL 特性 | 出现次数 | FeatherRender 现状 |")
    w("|---|---|---|")
    current = {"#version 指令": "跳过该行（支持）", "#moj_import（MC 自己的 include 预处理器）": "不支持（需在 MC 预处理后或自行实现）",
               "sampler2D 采样": "支持 texture()", "for 循环": "不支持", "while 循环": "不支持",
               "discard": "不支持", "非 main 的自定义函数": "不支持", "数组声明 / 索引": "不支持",
               "结构体 struct": "不支持", "uniform 块（UBO）": "不支持", "整型顶点属性（ivec2/ivec3/ivec4）": "部分（ivec 类型存在）",
               "#define 宏": "不支持", "gl_FragDepth 写入": "不支持", "多个颜色输出（MRT）": "不支持"}
    for label, _, _ in SHADER_FEATURES:
        w(f"| {label} | {feat[label]} | {current.get(label, '不支持')} |")
    w("")
    w("## 3. 结论 / 下一步")
    w("")
    w("- Phase 1（已完成原型）：`src/FeatherRender.Native` 把 GL 3.3 core 的 374 条命令全部按 C ABI 导出为 `libGL.dylib`，")
    w("  102 条转发到 FeatherRender 已有实现，其余走 stub 并记录。`tests/McGlHarness` 用纯 C + dlopen 验证通过。")
    w("- 真正跑 MC 前必须补：上表「缺失 / stub」里 MC 启动会用到的 GL 入口（FBO 相关、`glBlitFramebuffer`、`glMapBufferRange`、")
    w("  `glFenceSync`、`glGetString` 的扩展列表、`glGetIntegerv` 更多查询项、`glPolygonOffset`、`glScissor` 等），以及第 2 节全部 GLSL 特性。")
    open(args.out, "w", encoding="utf-8").write("\n".join(out) + "\n")
    print(f"写出 {args.out}：LWJGL 方法 {len(by_method)} 个 → C 入口 {len(rows)} 个（已适配 {used_impl} / stub {used_stub} / 缺失 {used_missing}）")
    return 0


if __name__ == "__main__":
    sys.exit(main())
