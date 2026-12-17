#!/usr/bin/env python3
"""把官方 GLFW 3.4 头文件（glfw3.h）解析成 glfw_api.json（函数签名 + 常量）。

用法：python3 tools/glfw_abi/make_api.py --header /path/to/glfw3.h --out tools/glfw_abi/glfw_api.json
头文件可从 https://raw.githubusercontent.com/glfw/glfw/3.4/include/GLFW/glfw3.h 下载。
另补上 macOS 原生访问器（GLFW_EXPOSE_NATIVE_COCOA 才会声明的那几个）。
"""
import argparse
import json
import re

EXTRA = [
    ("nint", "glfwGetCocoaMonitor", "nint monitor"),
    ("nint", "glfwGetCocoaWindow", "nint window"),
    ("nint", "glfwGetNSGLContext", "nint window"),
]


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--header", required=True)
    ap.add_argument("--out", required=True)
    args = ap.parse_args()

    raw = open(args.header, encoding="utf-8").read()

    # ---- 常量 ----
    defines = {}
    for m in re.finditer(r"^#define\s+(GLFW_[A-Z0-9_]+)\s+(.+?)\s*(?:/\*.*)?$", raw, re.M):
        name, value = m.group(1), m.group(2).strip()
        if name.endswith("_DEFINED"):
            continue
        if re.fullmatch(r"-?(?:0x[0-9A-Fa-f]+|\d+)", value):
            defines[name] = int(value, 16) if value.lower().startswith(("0x", "-0x")) else int(value)

    # ---- 函数 ----
    code = re.sub(r"/\*.*?\*/", "", raw, flags=re.S)
    code = re.sub(r"//[^\n]*", "", code)
    funcs = []
    for m in re.finditer(r"GLFWAPI\s+([A-Za-z0-9_ \*]+?)\s*(glfw[A-Za-z0-9_]+)\s*\(([^;]*?)\)\s*;", code, re.S):
        funcs.append({
            "ret": " ".join(m.group(1).split()),
            "name": m.group(2),
            "params": " ".join(m.group(3).split()),
        })
    have = {f["name"] for f in funcs}
    for ret, name, params in EXTRA:
        if name not in have:
            funcs.append({"ret": ret, "name": name, "params": params})

    json.dump({
        "source": "GLFW 3.4 include/GLFW/glfw3.h (+ macOS native accessors)",
        "functions": funcs,
        "defines": defines,
    }, open(args.out, "w", encoding="utf-8"), indent=1, ensure_ascii=False)
    print(f"functions={len(funcs)} defines={len(defines)} -> {args.out}")


if __name__ == "__main__":
    main()
