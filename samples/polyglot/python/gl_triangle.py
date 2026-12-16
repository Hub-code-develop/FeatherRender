#!/usr/bin/env python3
"""Python（标准库 ctypes）直接加载 FeatherRender 的 libGL —— 不经过 C#、不经过 LWJGL。

用法： python3 samples/polyglot/python/gl_triangle.py <libGL.dylib>
做的事：fr_gl_initialize → 标准 OpenGL 调用画三角形 → glReadPixels 校验像素，
        再用 fr_gl_disguise 切换伪装档案验证 glGetString / glGetIntegerv / glGetStringi 跟着变。
"""
import ctypes
import os
import sys

W, H = 320, 240

GL_DEPTH_BUFFER_BIT = 0x0100
GL_COLOR_BUFFER_BIT = 0x4000
GL_DEPTH_TEST = 0x0B71
GL_VERTEX_SHADER = 0x8B31
GL_FRAGMENT_SHADER = 0x8B30
GL_COMPILE_STATUS = 0x8B81
GL_LINK_STATUS = 0x8B82
GL_ARRAY_BUFFER = 0x8892
GL_STATIC_DRAW = 0x88E4
GL_FLOAT = 0x1406
GL_TRIANGLES = 0x0004
GL_RGBA = 0x1908
GL_UNSIGNED_BYTE = 0x1401
GL_VENDOR, GL_RENDERER, GL_VERSION, GL_EXTENSIONS = 0x1F00, 0x1F01, 0x1F02, 0x1F03
GL_MAJOR_VERSION, GL_MINOR_VERSION, GL_NUM_EXTENSIONS, GL_CONTEXT_PROFILE_MASK = 0x821B, 0x821C, 0x821D, 0x9126

failures = []


def check(label: str, ok: bool) -> None:
    print(("[通过] " if ok else "[失败] ") + label)
    if not ok:
        failures.append(label)


def bind(lib, name, restype, argtypes):
    fn = getattr(lib, name)
    fn.restype = restype
    fn.argtypes = argtypes
    return fn


def main() -> int:
    lib_path = sys.argv[1] if len(sys.argv) > 1 else os.environ.get("FR_LIB", "")
    if not lib_path or not os.path.isfile(lib_path):
        print(f"用法: {sys.argv[0]} <libGL.dylib>（或设置 FR_LIB）", file=sys.stderr)
        return 2
    lib = ctypes.CDLL(lib_path)

    c = ctypes
    fr_init = bind(lib, "fr_gl_initialize", None, [c.c_int, c.c_int])
    glGetString = bind(lib, "glGetString", c.c_char_p, [c.c_uint])
    glGetError = bind(lib, "glGetError", c.c_uint, [])
    glViewport = bind(lib, "glViewport", None, [c.c_int, c.c_int, c.c_int, c.c_int])
    glEnable = bind(lib, "glEnable", None, [c.c_uint])
    glClearColor = bind(lib, "glClearColor", None, [c.c_float, c.c_float, c.c_float, c.c_float])
    glClearDepth = bind(lib, "glClearDepth", None, [c.c_double])
    glClear = bind(lib, "glClear", None, [c.c_uint])
    glCreateShader = bind(lib, "glCreateShader", c.c_uint, [c.c_uint])
    glShaderSource = bind(lib, "glShaderSource", None, [c.c_uint, c.c_int, c.POINTER(c.c_char_p), c.c_void_p])
    glCompileShader = bind(lib, "glCompileShader", None, [c.c_uint])
    glGetShaderiv = bind(lib, "glGetShaderiv", None, [c.c_uint, c.c_uint, c.POINTER(c.c_int)])
    glGetShaderInfoLog = bind(lib, "glGetShaderInfoLog", None, [c.c_uint, c.c_int, c.c_void_p, c.c_char_p])
    glCreateProgram = bind(lib, "glCreateProgram", c.c_uint, [])
    glAttachShader = bind(lib, "glAttachShader", None, [c.c_uint, c.c_uint])
    glLinkProgram = bind(lib, "glLinkProgram", None, [c.c_uint])
    glGetProgramiv = bind(lib, "glGetProgramiv", None, [c.c_uint, c.c_uint, c.POINTER(c.c_int)])
    glUseProgram = bind(lib, "glUseProgram", None, [c.c_uint])
    glGetUniformLocation = bind(lib, "glGetUniformLocation", c.c_int, [c.c_uint, c.c_char_p])
    glUniform4f = bind(lib, "glUniform4f", None, [c.c_int, c.c_float, c.c_float, c.c_float, c.c_float])
    glGenVertexArrays = bind(lib, "glGenVertexArrays", None, [c.c_int, c.POINTER(c.c_uint)])
    glBindVertexArray = bind(lib, "glBindVertexArray", None, [c.c_uint])
    glGenBuffers = bind(lib, "glGenBuffers", None, [c.c_int, c.POINTER(c.c_uint)])
    glBindBuffer = bind(lib, "glBindBuffer", None, [c.c_uint, c.c_uint])
    glBufferData = bind(lib, "glBufferData", None, [c.c_uint, c.c_ssize_t, c.c_void_p, c.c_uint])
    glEnableVertexAttribArray = bind(lib, "glEnableVertexAttribArray", None, [c.c_uint])
    glVertexAttribPointer = bind(lib, "glVertexAttribPointer", None,
                                 [c.c_uint, c.c_int, c.c_uint, c.c_ubyte, c.c_int, c.c_void_p])
    glDrawArrays = bind(lib, "glDrawArrays", None, [c.c_uint, c.c_int, c.c_int])
    glFinish = bind(lib, "glFinish", None, [])
    glReadPixels = bind(lib, "glReadPixels", None,
                        [c.c_int, c.c_int, c.c_int, c.c_int, c.c_uint, c.c_uint, c.c_void_p])
    glGetIntegerv = bind(lib, "glGetIntegerv", None, [c.c_uint, c.POINTER(c.c_int)])
    glGetStringi = bind(lib, "glGetStringi", c.c_char_p, [c.c_uint, c.c_uint])
    fr_disguise = bind(lib, "fr_gl_disguise", c.c_int, [c.c_char_p])
    fr_persona = bind(lib, "fr_gl_persona", c.c_char_p, [])
    fr_report = bind(lib, "fr_gl_stub_report", c.c_int, [c.c_char_p, c.c_int])

    # ---------------- 1. 只用标准 OpenGL 入口画三角形
    fr_init(W, H)
    print(f"GL_VENDOR   : {glGetString(GL_VENDOR).decode()}")
    print(f"GL_RENDERER : {glGetString(GL_RENDERER).decode()}")
    print(f"GL_VERSION  : {glGetString(GL_VERSION).decode()}")

    glViewport(0, 0, W, H)
    glEnable(GL_DEPTH_TEST)
    glClearColor(0.10, 0.16, 0.22, 1.0)
    glClearDepth(1.0)
    glClear(GL_COLOR_BUFFER_BIT | GL_DEPTH_BUFFER_BIT)

    vs = (b"#version 330 core\n"
          b"layout(location = 0) in vec2 aPos;\n"
          b"void main() { gl_Position = vec4(aPos, 0.0, 1.0); }\n")
    fs = (b"#version 330 core\n"
          b"uniform vec4 uColor;\n"
          b"out vec4 fragColor;\n"
          b"void main() { fragColor = uColor; }\n")

    def make_shader(kind, src):
        sh = glCreateShader(kind)
        arr = (c.c_char_p * 1)(src)
        glShaderSource(sh, 1, arr, None)
        glCompileShader(sh)
        ok = c.c_int(0)
        glGetShaderiv(sh, GL_COMPILE_STATUS, c.byref(ok))
        if not ok.value:
            log = c.create_string_buffer(1024)
            glGetShaderInfoLog(sh, 1024, None, log)
            raise RuntimeError("shader 编译失败: " + log.value.decode())
        return sh

    prog = glCreateProgram()
    glAttachShader(prog, make_shader(GL_VERTEX_SHADER, vs))
    glAttachShader(prog, make_shader(GL_FRAGMENT_SHADER, fs))
    glLinkProgram(prog)
    ok = c.c_int(0)
    glGetProgramiv(prog, GL_LINK_STATUS, c.byref(ok))
    if not ok.value:
        raise RuntimeError("程序链接失败")
    glUseProgram(prog)
    glUniform4f(glGetUniformLocation(prog, b"uColor"), 0.90, 0.35, 0.85, 1.0)

    tri = (c.c_float * 6)(-1.0, -1.0, -0.1, -1.0, -0.55, 0.9)
    vao, vbo = c.c_uint(0), c.c_uint(0)
    glGenVertexArrays(1, c.byref(vao))
    glBindVertexArray(vao.value)
    glGenBuffers(1, c.byref(vbo))
    glBindBuffer(GL_ARRAY_BUFFER, vbo.value)
    glBufferData(GL_ARRAY_BUFFER, c.sizeof(tri), tri, GL_STATIC_DRAW)
    glEnableVertexAttribArray(0)
    glVertexAttribPointer(0, 2, GL_FLOAT, 0, 2 * c.sizeof(c.c_float), None)
    glDrawArrays(GL_TRIANGLES, 0, 3)
    glFinish()

    px = (c.c_ubyte * (W * H * 4))()
    glReadPixels(0, 0, W, H, GL_RGBA, GL_UNSIGNED_BYTE, px)
    err = glGetError()
    pi = (H // 2 * W + W // 4) * 4      # 三角形内
    po = (H // 4 * W + W * 3 // 4) * 4  # 清屏区
    got_in = tuple(px[pi:pi + 4])
    got_out = tuple(px[po:po + 4])
    print(f"三角形内像素: {got_in}  期望 ≈ (230, 89, 217, 255)")
    print(f"清屏区像素  : {got_out}  期望 ≈ (26, 41, 56, 255)")
    check("Python ctypes 调用者拿到了 FeatherRender 渲染的像素",
          err == 0 and abs(got_in[0] - 230) <= 1 and abs(got_in[1] - 89) <= 1 and abs(got_in[2] - 217) <= 1
          and abs(got_out[0] - 26) <= 1 and abs(got_out[1] - 41) <= 1 and abs(got_out[2] - 56) <= 1)

    # ---------------- 2. 伪装档案：fr_gl_disguise("opengl-4.6")
    print(f"默认伪装档案: {fr_persona().decode()}")
    rc = fr_disguise(b"opengl-4.6")
    maj, mnr, nexts, mask = c.c_int(0), c.c_int(0), c.c_int(0), c.c_int(0)
    glGetIntegerv(GL_MAJOR_VERSION, c.byref(maj))
    glGetIntegerv(GL_MINOR_VERSION, c.byref(mnr))
    glGetIntegerv(GL_NUM_EXTENSIONS, c.byref(nexts))
    glGetIntegerv(GL_CONTEXT_PROFILE_MASK, c.byref(mask))
    ver = glGetString(GL_VERSION)
    ext0 = glGetStringi(GL_EXTENSIONS, 0)
    print(f"伪装后档案  : {fr_persona().decode()}")
    print(f"GL_VERSION  : {ver.decode()} / {maj.value}.{mnr.value} (mask={mask.value}, 扩展 {nexts.value} 个, [0]={ext0.decode()})")
    check("fr_gl_disguise('opengl-4.6') 让版本 / 扩展 / glGetStringi 全部随档案切换",
          rc == 0 and b"4.6.0" in ver and maj.value == 4 and mnr.value == 6 and mask.value == 1
          and nexts.value == 4 and ext0 == b"GL_KHR_debug")

    manifest = ("vendor = Acme Graphics\nrenderer = Acme SoftGPU 9000\nversion = 4.6.0 Acme\n"
                "major = 4; minor = 6\nextension = GL_ACME_soft_raster\n").encode()
    rc = fr_disguise(manifest)
    check("自定义清单伪装：vendor / renderer 被替换且扩展追加一条",
          rc == 0 and glGetString(GL_VENDOR) == b"Acme Graphics"
          and glGetString(GL_RENDERER) == b"Acme SoftGPU 9000"
          and glGetString(GL_EXTENSIONS).startswith(b"GL_KHR_debug"))
    rc = fr_disguise(b"opengl-4.7")
    check("未知伪装目标被拒绝", rc != 0)
    rc = fr_disguise(b"featherrender")
    check("fr_gl_disguise('featherrender') 恢复如实自报 4.5.0",
          rc == 0 and glGetString(GL_VERSION) == b"4.5.0 FeatherRender")

    # ---------------- 3. 没有任何命令落到 stub
    report = c.create_string_buffer(4096)
    n = fr_report(report, 4095)
    print(f"stub 调用统计（{n} 字节）: {report.value.decode() or '(无)'}")
    check("Python 路径上没有任何 GL 命令落到 stub", n == 0)

    print(f"[{'通过' if not failures else '失败'}] Python (ctypes) 多语言验证：{len(failures)} 项失败")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
