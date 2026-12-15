#!/usr/bin/env python3
"""gl_abi — Khronos gl.xml  ->  FeatherRender.Native 的 C ABI 导出层。

做的事：
  1. 取出 GL 4.5 core profile 的全部命令（含 <remove profile="core"> 的剔除），外加 KHR_debug
     及 MC 用到的 ARB_debug_output / EXT_debug_label / EXT_debug_marker 老别名。
  2. 把每条命令映射成 C ABI 等价的 C# 签名（标量 / 裸指针）。
  3. 生成 GlExports.g.cs：每个 gl* 一个 [UnmanagedCallersOnly(EntryPoint="gl*")] 包装，
     转调手写的 GlAbi 适配器。
  4. 扫手写适配器（GlAbi.cs）里已经实现的函数名，其余命令自动生成 stub（记录调用并返回 0），
     保证动态链接时符号一个不缺。
  5. 输出 gl_exports.txt 清单，供 Phase 0 覆盖度检查使用。

用法：
    python3 tools/gl_abi/gen_gl_abi.py --xml registry/gl.xml \
        --abi src/FeatherRender.Native/GlAbi.cs \
        --out src/FeatherRender.Native/Generated
"""
from __future__ import annotations

import argparse
import os
import re
import sys
import xml.etree.ElementTree as ET
from dataclasses import dataclass, field

MAX_CORE_VERSION = (4, 5)

# MC 会用到 KHR_debug 本体以及它的 ARB/EXT 老别名，一并导出（否则 dlopen 时符号缺失）。
DEBUG_EXTENSIONS = {
    "GL_KHR_debug", "GL_ARB_debug_output", "GL_EXT_debug_label", "GL_EXT_debug_marker",
}

SCALARS = {
    "GLenum": "uint", "GLbitfield": "uint", "GLboolean": "byte", "GLbyte": "sbyte",
    "GLshort": "short", "GLint": "int", "GLsizei": "int", "GLfixed": "int", "GLclampx": "int",
    "GLubyte": "byte", "GLushort": "ushort", "GLuint": "uint", "GLfloat": "float",
    "GLclampf": "float", "GLdouble": "double", "GLclampd": "double",
    "GLintptr": "nint", "GLsizeiptr": "nint", "GLint64": "long", "GLuint64": "ulong",
    "GLsync": "nint", "GLchar": "byte", "GLhalf": "ushort", "void": "void",
    # 回调一律降级成裸函数指针，由适配层决定怎么转发（delegate* unmanaged）。
    "GLDEBUGPROC": "nint", "GLDEBUGPROCARB": "nint", "GLDEBUGPROCAMD": "nint",
    "GLDEBUGPROCKHR": "nint", "GLVULKANPROCNV": "nint",
}

CS_KEYWORDS = {
    "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked",
    "class", "const", "continue", "decimal", "default", "delegate", "do", "double", "else",
    "enum", "event", "explicit", "extern", "false", "finally", "fixed", "float", "for",
    "foreach", "goto", "if", "implicit", "in", "int", "interface", "internal", "is", "lock",
    "long", "namespace", "new", "null", "object", "operator", "out", "override", "params",
    "private", "protected", "public", "readonly", "ref", "return", "sbyte", "sealed", "short",
    "sizeof", "stackalloc", "static", "string", "struct", "switch", "this", "throw", "true",
    "try", "typeof", "uint", "ulong", "unchecked", "unsafe", "ushort", "using", "virtual",
    "void", "volatile", "while", "record", "var", "dynamic",
}


@dataclass
class Param:
    name: str
    cs_type: str


@dataclass
class Command:
    name: str
    ret: str
    ret_ptr: bool
    params: list[Param] = field(default_factory=list)
    version: str = ""

    @property
    def arg_types(self) -> str:
        return ", ".join(p.cs_type for p in self.params)

    @property
    def arg_names(self) -> str:
        return ", ".join(p.name for p in self.params)

    def decl(self, method: str | None = None) -> str:
        m = method or self.name
        ps = ", ".join(f"{p.cs_type} {p.name}".replace("*", "*") for p in self.params)
        return f"{self.ret} {m}({ps})"


def strip_name(raw: str, name: str) -> str:
    i = raw.rfind(name)
    return raw[:i] + raw[i + len(name):] if i >= 0 else raw


def map_type(raw: str) -> str | None:
    s = raw.replace("const", " ").replace("struct", " ").strip()
    depth = 0
    while s.endswith("*"):
        depth += 1
        s = s[:-1].strip()
    if s not in SCALARS:
        return None
    cs = SCALARS[s]
    if depth == 0:
        return cs
    if cs == "void":
        return "void*" if depth == 1 else "void**"
    return f"{cs}{'*' * depth}"


def collect(root: ET.Element) -> tuple[list[Command], list[str]]:
    raw = {}
    for c in root.find("commands"):
        proto = c.find("proto")
        if proto is None:
            continue
        nm = proto.find("name")
        if nm is None:
            continue
        raw[nm.text] = c

    needed: dict[str, str] = {}

    def want(name: str, feature: str):
        needed.setdefault(name, feature)

    feats = sorted(
        (f for f in root.findall("feature") if f.get("api") == "gl"),
        key=lambda f: tuple(int(x) for x in f.get("number").split(".")),
    )
    for feat in feats:
        num = tuple(int(x) for x in feat.get("number").split("."))
        if num > MAX_CORE_VERSION:
            continue
        for req in feat.findall("require"):
            for cmd in req.findall("command"):
                want(cmd.get("name"), feat.get("name"))
        for rem in feat.findall("remove"):
            if rem.get("profile") in (None, "core"):
                for cmd in rem.findall("command"):
                    needed.pop(cmd.get("name"), None)

    # 调试扩展：KHR_debug 本体 + ARB/EXT 别名。want() 用 setdefault，核心里已有的命令不会被覆盖版本。
    for ext in root.findall("extensions/extension"):
        if ext.get("name") not in DEBUG_EXTENSIONS:
            continue
        for req in ext.findall("require"):
            for cmd in req.findall("command"):
                want(cmd.get("name"), ext.get("name"))

    cmds: list[Command] = []
    skipped: list[str] = []
    for name, version in needed.items():
        node = raw.get(name)
        if node is None:
            skipped.append(f"{name}: gl.xml 无定义")
            continue
        proto = node.find("proto")
        ret_raw = strip_name("".join(proto.itertext()), name).strip()
        rt = map_type(ret_raw)
        if rt is None:
            skipped.append(f"{name}: 返回类型 {ret_raw!r}")
            continue
        params: list[Param] = []
        bad = None
        for p in node.findall("param"):
            pn = p.find("name")
            if pn is None:
                bad = f"{name}: 无名参数"
                break
            praw = strip_name("".join(p.itertext()), pn.text)
            ct = map_type(praw)
            if ct is None:
                bad = f"{name}: 参数类型 {praw.strip()!r}"
                break
            pname = pn.text
            if pname in CS_KEYWORDS:
                pname = "@" + pname
            params.append(Param(pname, ct))
        if bad:
            skipped.append(bad)
            continue
        cmds.append(Command(name, rt, "*" in rt, params, version))
    return cmds, skipped


def parse_abi_names(paths: list[str]) -> set[str]:
    names: set[str] = set()
    pat = re.compile(r"public\s+static\s+(?:unsafe\s+)?[\w\*\[\]<>?., ]+?\b(gl\w+)\s*\(")
    for path in paths:
        if not os.path.isfile(path):
            continue
        for m in pat.finditer(open(path, encoding="utf-8").read()):
            names.add(m.group(1))
    return names


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--xml", required=True)
    ap.add_argument("--abi", nargs="+", required=True, help="手写适配器源文件（用于探测已实现函数）")
    ap.add_argument("--out", required=True)
    args = ap.parse_args()

    root = ET.parse(args.xml).getroot()
    cmds, skipped = collect(root)
    abi = parse_abi_names(args.abi)
    os.makedirs(args.out, exist_ok=True)

    # ---- GlExports.g.cs：C ABI 入口
    ex = [
        "// <auto-generated> 由 tools/gl_abi/gen_gl_abi.py 从 Khronos gl.xml 生成，请勿手改。",
        f"// 覆盖：OpenGL {MAX_CORE_VERSION[0]}.{MAX_CORE_VERSION[1]} core profile + KHR_debug/ARB/EXT 调试别名，共 {len(cmds)} 条命令。",
        "using System.Runtime.InteropServices;",
        "",
        "namespace FeatherRender.Native;",
        "",
        "public static unsafe partial class GlExports",
        "{",
    ]
    for c in cmds:
        ex.append(f'    [UnmanagedCallersOnly(EntryPoint = "{c.name}")]')
        ex.append(f"    public static {c.decl()} => GlAbi.{c.name}({c.arg_names});")
    ex.append("}")
    open(os.path.join(args.out, "GlExports.g.cs"), "w", encoding="utf-8").write("\n".join(ex) + "\n")

    # ---- GlAbiStubs.g.cs：未实现命令的占位
    stubs = [
        "// <auto-generated> 由 tools/gl_abi/gen_gl_abi.py 生成，请勿手改。",
        "// 还没有适配器（GlAbi.cs）的 GL 命令：调用被记录并返回默认值，保证符号齐全、程序能跑下去。",
        "",
        "namespace FeatherRender.Native;",
        "",
        "public static unsafe partial class GlAbi",
        "{",
    ]
    implemented = 0
    for c in cmds:
        if c.name in abi:
            implemented += 1
            continue
        ret = "" if c.ret == "void" else "return default; "
        stubs.append(f"    public static {c.decl()} {{ StubStats.Record(\"{c.name}\"); {ret}}}")
    stubs.append("}")
    open(os.path.join(args.out, "GlAbiStubs.g.cs"), "w", encoding="utf-8").write("\n".join(stubs) + "\n")

    # ---- 清单（Phase 0 覆盖度检查用）
    with open(os.path.join(args.out, "gl_exports.txt"), "w", encoding="utf-8") as f:
        for c in cmds:
            f.write(f"{c.name}\t{'impl' if c.name in abi else 'stub'}\t{c.version}\n")

    print(f"GL {MAX_CORE_VERSION[0]}.{MAX_CORE_VERSION[1]} core: {len(cmds)} 条命令；手写适配器 {implemented} 条，stub {len(cmds) - implemented} 条；跳过 {len(skipped)} 条")
    for s in skipped:
        print("  跳过:", s)
    extra = sorted(abi - {c.name for c in cmds})
    if extra:
        print("  注意：GlAbi 里存在不属于导出集合的方法：", ", ".join(extra))
    return 0


if __name__ == "__main__":
    sys.exit(main())
