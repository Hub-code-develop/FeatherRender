#!/usr/bin/env python3
"""gen_hijack_bridge — 从 Khronos gl.xml 生成 JVM 字节码劫持用的 JNI 桥。

生成（到 --out 目录）：
  featherrender/hijack/GLBridge.java   Java 侧：GL 4.5 core + KHR_debug 全部命令的 static native 方法
                                       （参数按 C ABI 风格映射：枚举/整型→int、GLboolean→byte、
                                       指针/尺寸→long），外加几个非 GL 的内存小工具。
  fr_bridge_jni.c                      C 侧：每个 native 方法一个 JNI 导出函数，懒加载 dlsym("glXxx")
                                       后直接转发到 FR_LIB 指向的 libGL（也就是 FeatherRender）。

Java 签名和 C 导出函数名从同一份 gl.xml 推导，保证一一对应（不存在重载，JNI 短名即可解析）。
"""
from __future__ import annotations

import argparse
import os
import sys
import xml.etree.ElementTree as ET

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "gl_abi"))
from gen_gl_abi import Command, collect  # noqa: E402

# C# 类型（gen_gl_abi.map_type 的结果）→ (Java 类型, JNI 类型, 从 JNI 参数转 C 实参的写法)
SCALAR_JAVA = {
    "void":   ("void",   "void",   ""),
    "int":    ("int",    "jint",   "(int)"),
    "uint":   ("int",    "jint",   "(unsigned int)"),
    "float":  ("float",  "jfloat", "(float)"),
    "double": ("double", "jdouble", "(double)"),
    "byte":   ("byte",   "jbyte",  "(unsigned char)"),
    "sbyte":  ("byte",   "jbyte",  "(signed char)"),
    "short":  ("short",  "jshort", "(short)"),
    "ushort": ("short",  "jshort", "(unsigned short)"),
    "long":   ("long",   "jlong",  "(long long)"),
    "ulong":  ("long",   "jlong",  "(unsigned long long)"),
    "nint":   ("long",   "jlong",  "(intptr_t)"),
}
POINTER_JAVA = ("long", "jlong")

# C 侧拼写（函数指针 typedef 用）
C_SPELL = {
    "void": "void", "int": "int", "uint": "unsigned int", "float": "float", "double": "double",
    "byte": "unsigned char", "sbyte": "signed char", "short": "short", "ushort": "unsigned short",
    "long": "long long", "ulong": "unsigned long long", "nint": "intptr_t",
}


def split_type(cs: str) -> tuple[str, int]:
    base = cs.rstrip("*")
    return base, len(cs) - len(base)


def c_decl(cs: str) -> str:
    base, depth = split_type(cs)
    if base == "void" and depth == 0:
        return "void"
    stars = "*" * depth
    return f"{C_SPELL[base]}{' ' if stars else ''}{stars}"


def java_param(cs: str) -> tuple[str, str, str]:
    """返回 (Java 类型, JNI 类型, C 实参写法)。"""
    base, depth = split_type(cs)
    if depth > 0:
        return POINTER_JAVA[0], POINTER_JAVA[1], f"({c_decl(cs)})(intptr_t)"
    jt, jn, cast = SCALAR_JAVA[base]
    return jt, jn, cast


def jni_mangle(name: str) -> str:
    return name.replace("_", "_1")


HELPERS_C = r"""
/* ---------------------------------------------------------------- 桥自身的小工具（非 GL 命令） */

static void *fr_fn_fr_gl_initialize;
static int (*fr_fn_fr_gl_disguise)(const char *);
static const char *(*fr_fn_fr_gl_persona)(void);

JNIEXPORT void JNICALL Java_featherrender_hijack_GLBridge_init(JNIEnv *env, jclass cls, jint w, jint h)
{
    (void)env; (void)cls;
    if (!fr_fn_fr_gl_initialize) fr_fn_fr_gl_initialize = fr_sym("fr_gl_initialize");
    ((void (*)(int, int))fr_fn_fr_gl_initialize)((int)w, (int)h);
}

JNIEXPORT jint JNICALL Java_featherrender_hijack_GLBridge_disguise(JNIEnv *env, jclass cls, jstring target)
{
    (void)cls;
    if (!fr_fn_fr_gl_disguise) fr_fn_fr_gl_disguise = (int (*)(const char *))fr_sym("fr_gl_disguise");
    const char *utf = (*env)->GetStringUTFChars(env, target, NULL);
    int rc = fr_fn_fr_gl_disguise(utf);
    (*env)->ReleaseStringUTFChars(env, target, utf);
    return (jint)rc;
}

JNIEXPORT jstring JNICALL Java_featherrender_hijack_GLBridge_persona(JNIEnv *env, jclass cls)
{
    (void)cls;
    if (!fr_fn_fr_gl_persona) fr_fn_fr_gl_persona = (const char *(*)(void))fr_sym("fr_gl_persona");
    return (*env)->NewStringUTF(env, fr_fn_fr_gl_persona());
}

JNIEXPORT jlong JNICALL Java_featherrender_hijack_GLBridge_allocCString(JNIEnv *env, jclass cls, jstring s)
{
    (void)cls;
    const char *utf = (*env)->GetStringUTFChars(env, s, NULL);
    char *copy = strdup(utf ? utf : "");
    (*env)->ReleaseStringUTFChars(env, s, utf);
    return (jlong)(intptr_t)copy;
}

JNIEXPORT jlong JNICALL Java_featherrender_hijack_GLBridge_allocCStringArray(JNIEnv *env, jclass cls, jobjectArray arr)
{
    (void)cls;
    jsize n = (*env)->GetArrayLength(env, arr);
    char **out = (char **)calloc((size_t)(n > 0 ? n : 1), sizeof(char *));
    for (jsize i = 0; i < n; i++) {
        jstring s = (jstring)(*env)->GetObjectArrayElement(env, arr, i);
        const char *utf = (*env)->GetStringUTFChars(env, s, NULL);
        out[i] = strdup(utf ? utf : "");
        (*env)->ReleaseStringUTFChars(env, s, utf);
        (*env)->DeleteLocalRef(env, s);
    }
    return (jlong)(intptr_t)out;
}

JNIEXPORT jlong JNICALL Java_featherrender_hijack_GLBridge_allocBytes(JNIEnv *env, jclass cls, jint bytes)
{
    (void)env; (void)cls;
    return (jlong)(intptr_t)calloc(1, (size_t)(bytes > 0 ? bytes : 1));
}

JNIEXPORT void JNICALL Java_featherrender_hijack_GLBridge_putFloats(JNIEnv *env, jclass cls, jlong address, jfloatArray values)
{
    (void)cls;
    jsize n = (*env)->GetArrayLength(env, values);
    jfloat *p = (*env)->GetFloatArrayElements(env, values, NULL);
    if (p) {
        memcpy((void *)(intptr_t)address, p, (size_t)n * sizeof(jfloat));
        (*env)->ReleaseFloatArrayElements(env, values, p, JNI_ABORT);
    }
}

JNIEXPORT jint JNICALL Java_featherrender_hijack_GLBridge_getInt(JNIEnv *env, jclass cls, jlong address)
{
    (void)env; (void)cls;
    int v;
    memcpy(&v, (const void *)(intptr_t)address, sizeof v);
    return (jint)v;
}

JNIEXPORT jint JNICALL Java_featherrender_hijack_GLBridge_getByte(JNIEnv *env, jclass cls, jlong address)
{
    (void)env; (void)cls;
    unsigned char v;
    memcpy(&v, (const void *)(intptr_t)address, sizeof v);
    return (jint)v;
}

JNIEXPORT void JNICALL Java_featherrender_hijack_GLBridge_free(JNIEnv *env, jclass cls, jlong address)
{
    (void)env; (void)cls;
    free((void *)(intptr_t)address);
}
"""

JAVA_HELPERS = """    // ---- 桥自身的小工具（非 GL 命令）：初始化 / 伪装档案 / 给没有 MemoryStack 的调用者准备 C 内存
    public static native void init(int width, int height);
    public static native int disguise(String target);
    public static native String persona();
    public static native long allocCString(String s);
    public static native long allocCStringArray(String[] strings);
    public static native long allocBytes(int bytes);
    public static native void putFloats(long address, float[] values);
    public static native int getInt(long address);
    public static native int getByte(long address);
    public static native void free(long address);
"""

C_HEAD = r"""// <auto-generated> 由 tools/hijack/gen_hijack_bridge.py 从 Khronos gl.xml 生成，请勿手改。
// JNI 桥：FeatherRender 的“字节码劫持”方案的 native 一侧。
// Java 的 GLBridge.glcXxx(...) → 这里懒加载 dlsym(FR_LIB, "glXxx") → 直接按 C ABI 调到 FeatherRender 的 libGL。
#include <jni.h>
#include <dlfcn.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

static void *fr_gl_handle;

static void *fr_sym(const char *name)
{
    if (!fr_gl_handle) {
        const char *path = getenv("FR_LIB");
        if (!path || !*path) {
            fprintf(stderr, "[fr-hijack] 未设置环境变量 FR_LIB（应指向 libGL.dylib / libGL.so）\n");
            abort();
        }
        fr_gl_handle = dlopen(path, RTLD_NOW | RTLD_GLOBAL);
        if (!fr_gl_handle) {
            fprintf(stderr, "[fr-hijack] dlopen(%s) 失败：%s\n", path, dlerror());
            abort();
        }
    }
    void *p = dlsym(fr_gl_handle, name);
    if (!p) {
        fprintf(stderr, "[fr-hijack] libGL 缺少符号：%s\n", name);
        abort();
    }
    return p;
}
"""


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--xml", required=True)
    ap.add_argument("--out", required=True)
    args = ap.parse_args()

    root = ET.parse(args.xml).getroot()
    cmds, skipped = collect(root)
    if skipped:
        print(f"警告：跳过了 {len(skipped)} 条命令：", "; ".join(skipped[:5]))

    java_dir = os.path.join(args.out, "featherrender", "hijack")
    os.makedirs(java_dir, exist_ok=True)

    # ---- GLBridge.java
    jl = [
        "// <auto-generated> 由 tools/hijack/gen_hijack_bridge.py 从 Khronos gl.xml 生成，请勿手改。",
        f"// FeatherRender 的 JVM 劫持桥：GL 4.5 core + KHR_debug 全部 {len(cmds)} 条命令（参数按 C ABI 风格：枚举/整型→int，GLboolean→byte，指针/尺寸→long）。",
        "package featherrender.hijack;",
        "",
        "public final class GLBridge",
        "{",
        "    private GLBridge() { }",
        "",
        '    static { System.loadLibrary("frhijack"); }',
        "",
        JAVA_HELPERS.rstrip(),
        "",
        "    // ---- GL 命令（与 FeatherRender 导出的 C ABI 同签名）",
    ]
    for c in cmds:
        ret_java = "void" if c.ret == "void" else java_param(c.ret)[0]
        ps = ", ".join(f"{java_param(p.cs_type)[0]} {p.name.lstrip('@')}" for p in c.params)
        jl.append(f"    public static native {ret_java} {c.name}({ps});")
    jl.append("}")
    open(os.path.join(java_dir, "GLBridge.java"), "w", encoding="utf-8").write("\n".join(jl) + "\n")

    # ---- fr_bridge_jni.c
    cl = [
        C_HEAD.rstrip(),
        "",
    ]
    for c in cmds:
        c_ret = c_decl(c.ret)
        c_params = ", ".join(f"{c_decl(p.cs_type)} {p.name.lstrip('@')}" for p in c.params) or "void"
        cl.append(f"typedef {c_ret} (*fr_fn_{c.name})({c_params});")
    cl.append(HELPERS_C.rstrip())
    cl.append("")
    cl.append("/* ---------------------------------------------------------------- GL 命令 */")
    for c in cmds:
        ret_jni = "void" if c.ret == "void" else java_param(c.ret)[1]
        jparams = ["JNIEnv *env", "jclass cls"]
        call_args = []
        for p in c.params:
            jt, jn, cast = java_param(p.cs_type)
            pname = p.name.lstrip("@")
            jparams.append(f"{jn} {pname}")
            call_args.append(f"{cast}{pname}" if cast else pname)
        cl.append(f"JNIEXPORT {ret_jni} JNICALL Java_featherrender_hijack_GLBridge_{jni_mangle(c.name)}({', '.join(jparams)})")
        cl.append("{")
        cl.append("    (void)env; (void)cls;")
        cl.append(f"    static fr_fn_{c.name} p;")
        cl.append(f'    if (!p) p = (fr_fn_{c.name})fr_sym("{c.name}");')
        invoke = f"p({', '.join(call_args)})"
        if c.ret == "void":
            cl.append(f"    {invoke};")
        elif "*" in c.ret:
            cl.append(f"    return (jlong)(intptr_t){invoke};")
        else:
            jt, jn, _ = SCALAR_JAVA[split_type(c.ret)[0]]
            if jn == "jlong":
                cl.append(f"    return (jlong){invoke};")
            else:
                cl.append(f"    return ({jn}){invoke};")
        cl.append("}")
    open(os.path.join(args.out, "fr_bridge_jni.c"), "w", encoding="utf-8").write("\n".join(cl) + "\n")

    print(f"生成 GLBridge.java（{len(cmds)} 条 GL 命令 + 10 个工具方法）与 fr_bridge_jni.c → {args.out}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
