/*
 * 纯 C 宿主：dlopen 假 GLFW（FeatherRender.Glfw 的 libglfw.dylib），按标准 GLFW 3 + GL 流程
 * 创建窗口 → MakeContextCurrent → glfwGetProcAddress 拿 GL 入口 → 画/清屏 → SwapBuffers → 读回帧校验。
 * 用来证明“FeatherRender 冒充 GLFW + OpenGL”对调用方透明，且 GLFW 的自有函数没有 stub。
 */
#include <dlfcn.h>
#include <stdio.h>
#include <stdlib.h>
#include <stdint.h>
#include <string.h>

static void *g_lib;
static int g_fail = 0;
static int g_last_w = -1, g_last_h = -1, g_cb_fired = 0;

static void check(const char *name, int ok) {
    printf("  %s %s\n", ok ? "[通过]" : "[失败]", name);
    if (!ok) g_fail++;
}

static void *sym(const char *name) {
    void *p = dlsym(g_lib, name);
    if (!p) { fprintf(stderr, "缺少符号 %s\n", name); g_fail++; }
    return p;
}

typedef void (*FBSizeFun)(void *window, int w, int h);
static void on_fb_size(void *win, int w, int h) { (void)win; g_last_w = w; g_last_h = h; g_cb_fired++; }

/* GL 函数原型（C ABI） */
typedef const unsigned char *(*PFNGETSTRING)(unsigned int name);
typedef void (*PFNCLEARCOLOR)(float r, float g, float b, float a);
typedef void (*PFNCLEAR)(unsigned int mask);
typedef void (*PFNENABLE)(unsigned int cap);
typedef void (*PFNDISABLE)(unsigned int cap);
typedef void (*PFNSCISSOR)(int x, int y, int w, int h);
typedef void (*PFNGETINTEGERV)(unsigned int pname, int *out);
typedef unsigned int (*PFNGETERROR)(void);

int main(int argc, char **argv) {
    if (argc < 3) { fprintf(stderr, "用法：%s <libglfw> <out.ppm>\n", argv[0]); return 2; }
    g_lib = dlopen(argv[1], RTLD_NOW | RTLD_LOCAL);
    if (!g_lib) { fprintf(stderr, "dlopen 失败：%s\n", dlerror()); return 2; }

    int (*glfwInit)(void) = sym("glfwInit");
    void (*glfwTerminate)(void) = sym("glfwTerminate");
    void (*glfwWindowHint)(int, int) = sym("glfwWindowHint");
    int (*glfwWindowHintString_unused)(int) = NULL; (void)glfwWindowHintString_unused;
    void *(*glfwCreateWindow)(int, int, const char *, void *, void *) = sym("glfwCreateWindow");
    void (*glfwDestroyWindow)(void *) = sym("glfwDestroyWindow");
    void (*glfwMakeContextCurrent)(void *) = sym("glfwMakeContextCurrent");
    void *(*glfwGetCurrentContext)(void) = sym("glfwGetCurrentContext");
    void *(*glfwGetProcAddress)(const char *) = sym("glfwGetProcAddress");
    void (*glfwSwapBuffers)(void *) = sym("glfwSwapBuffers");
    void (*glfwPollEvents)(void) = sym("glfwPollEvents");
    void (*glfwGetFramebufferSize)(void *, int *, int *) = sym("glfwGetFramebufferSize");
    void (*glfwGetWindowSize)(void *, int *, int *) = sym("glfwGetWindowSize");
    void (*glfwSetWindowSize)(void *, int, int) = sym("glfwSetWindowSize");
    FBSizeFun (*glfwSetFramebufferSizeCallback)(void *, FBSizeFun) = sym("glfwSetFramebufferSizeCallback");
    int (*glfwWindowShouldClose)(void *) = sym("glfwWindowShouldClose");
    void (*glfwSetWindowShouldClose)(void *, int) = sym("glfwSetWindowShouldClose");
    int (*glfwGetError)(const char **) = sym("glfwGetError");
    const char *(*glfwGetVersionString)(void) = sym("glfwGetVersionString");
    void (*glfwGetVersion)(int *, int *, int *) = sym("glfwGetVersion");
    int (*glfwGetPlatform)(void) = sym("glfwGetPlatform");
    void (*glfwSetClipboardString)(void *, const char *) = sym("glfwSetClipboardString");
    const char *(*glfwGetClipboardString)(void *) = sym("glfwGetClipboardString");
    void (*glfwGetCursorPos)(void *, double *, double *) = sym("glfwGetCursorPos");
    void (*glfwSetCursorPos)(void *, double, double) = sym("glfwSetCursorPos");
    const char *(*fr_glfw_backend)(void) = sym("fr_glfw_backend");
    int (*fr_glfw_stub_count)(void) = sym("fr_glfw_stub_count");
    int (*fr_glfw_frame_count)(void) = sym("fr_glfw_frame_count");
    void (*fr_glfw_frame_size)(int *, int *) = sym("fr_glfw_frame_size");
    int (*fr_glfw_read_frame)(unsigned char *, int) = sym("fr_glfw_read_frame");

    printf("=== 假 GLFW（FeatherRender.Glfw）纯 C 验证 ===\n");
    check("glfwInit 成功", glfwInit() == 1);
    printf("  后端：%s\n", fr_glfw_backend ? fr_glfw_backend() : "?");
    check("后端为合法值（headless 或 cocoa）",
          strcmp(fr_glfw_backend(), "headless") == 0 || strcmp(fr_glfw_backend(), "cocoa") == 0);
    printf("  版本字符串：%s，平台=0x%X\n", glfwGetVersionString(), glfwGetPlatform());

    int vmaj = -1, vmin = -1, vrev = -1;
    glfwGetVersion(&vmaj, &vmin, &vrev);
    check("glfwGetVersion 报 3.4.0", vmaj == 3 && vmin == 4 && vrev == 0);

    /* 模拟 MC / LWJGL 的窗口请求：GL 3.3 core，隐藏窗口 */
    glfwWindowHint(0x00022002, 3);      /* CONTEXT_VERSION_MAJOR */
    glfwWindowHint(0x00022003, 3);      /* CONTEXT_VERSION_MINOR */
    glfwWindowHint(0x00022008, 0x00032001); /* OPENGL_CORE_PROFILE */
    glfwWindowHint(0x00020004, 0);      /* VISIBLE = false */

    void *win = glfwCreateWindow(320, 240, "FR GLFW Harness", NULL, NULL);
    check("glfwCreateWindow 返回窗口", win != NULL);
    glfwMakeContextCurrent(win);
    check("glfwGetCurrentContext 一致", glfwGetCurrentContext() == win);

    int fw = 0, fh = 0, ww = 0, wh = 0;
    glfwGetFramebufferSize(win, &fw, &fh);
    glfwGetWindowSize(win, &ww, &wh);
    check("初始窗口 320x240 / 帧缓冲 320x240", ww == 320 && wh == 240 && fw == 320 && fh == 240);

    /* 通过 glfwGetProcAddress 拿 GL 入口 —— 这正是 LWJGL GL.createCapabilities 的路径 */
    PFNGETSTRING glGetString = (PFNGETSTRING)glfwGetProcAddress("glGetString");
    PFNCLEARCOLOR glClearColor = (PFNCLEARCOLOR)glfwGetProcAddress("glClearColor");
    PFNCLEAR glClear = (PFNCLEAR)glfwGetProcAddress("glClear");
    PFNENABLE glEnable = (PFNENABLE)glfwGetProcAddress("glEnable");
    PFNDISABLE glDisable = (PFNDISABLE)glfwGetProcAddress("glDisable");
    PFNSCISSOR glScissor = (PFNSCISSOR)glfwGetProcAddress("glScissor");
    PFNGETINTEGERV glGetIntegerv = (PFNGETINTEGERV)glfwGetProcAddress("glGetIntegerv");
    PFNGETERROR glGetError = (PFNGETERROR)glfwGetProcAddress("glGetError");
    check("glfwGetProcAddress 返回 glGetString/glClear 等真实入口",
          glGetString && glClearColor && glClear && glEnable && glDisable && glScissor && glGetIntegerv);
    check("glfwGetProcAddress 不存在的函数返回 NULL", glfwGetProcAddress("glFrNotARealEntry") == NULL);
    if (!glGetString || !glClearColor || !glClear) return 1;

    const char *ver = (const char *)glGetString(0x1F02); /* GL_VERSION */
    const char *ren = (const char *)glGetString(0x1F01); /* GL_RENDERER */
    const char *ven = (const char *)glGetString(0x1F00); /* GL_VENDOR */
    printf("  GL_VENDOR=%s | GL_RENDERER=%s | GL_VERSION=%s\n", ven, ren, ver);
    check("GL_VERSION 是 FeatherRender 4.5", ver && strstr(ver, "FeatherRender") != NULL && strncmp(ver, "4.5", 3) == 0);

    int glMajor = 0, glMinor = 0;
    glGetIntegerv(0x821B, &glMajor); /* GL_MAJOR_VERSION */
    glGetIntegerv(0x821C, &glMinor); /* GL_MINOR_VERSION */
    check("GL_MAJOR_VERSION / GL_MINOR_VERSION = 4 / 5", glMajor == 4 && glMinor == 5);

    /* 尺寸回调 */
    FBSizeFun old = glfwSetFramebufferSizeCallback(win, on_fb_size);
    check("glfwSetFramebufferSizeCallback 返回旧回调 NULL", old == NULL);
    glfwSetWindowSize(win, 400, 300);
    glfwGetFramebufferSize(win, &fw, &fh);
    check("glfwSetWindowSize 后帧缓冲 400x300 且回调被触发（一次）",
          fw == 400 && fh == 300 && g_cb_fired == 1 && g_last_w == 400 && g_last_h == 300);

    /* 画：全屏清成 (0.2,0.4,0.6)，再在左下角 12x12 用 scissor 清成 (1,0,0)，验证“自上而下”呈现方向 */
    glClearColor(0.2f, 0.4f, 0.6f, 1.0f);
    glClear(0x00004000); /* GL_COLOR_BUFFER_BIT */
    glEnable(0x0C11);    /* GL_SCISSOR_TEST */
    glScissor(0, 0, 12, 12);
    glClearColor(1.0f, 0.0f, 0.0f, 1.0f);
    glClear(0x00004000);
    glDisable(0x0C11);
    check("GL 错误队列干净", glGetError() == 0);

    glfwSwapBuffers(win);
    glfwPollEvents();

    check("fr_glfw_frame_count = 1", fr_glfw_frame_count() == 1);
    int frame_w = 0, frame_h = 0;
    fr_glfw_frame_size(&frame_w, &frame_h);
    check("呈现帧尺寸 400x300", frame_w == 400 && frame_h == 300);

    int cap = frame_w * frame_h * 4;
    unsigned char *rgba = (unsigned char *)malloc((size_t)cap);
    int got = fr_glfw_read_frame(rgba, cap);
    check("fr_glfw_read_frame 返回完整帧", got == cap);

    unsigned char *center = rgba + ((frame_h / 2) * frame_w + frame_w / 2) * 4;
    unsigned char *bottom_left = rgba + ((frame_h - 6) * frame_w + 6) * 4;
    unsigned char *top_left = rgba + (6 * frame_w + 6) * 4;
    check("背景像素 = (51,102,153)", abs(center[0] - 51) <= 1 && abs(center[1] - 102) <= 1 && abs(center[2] - 153) <= 1);
    check("左下角 scissor 区域呈红色（显示方向自上而下，y 翻转正确）",
          bottom_left[0] > 250 && bottom_left[1] < 5 && bottom_left[2] < 5);
    check("左上角仍是背景色", abs(top_left[0] - 51) <= 1 && abs(top_left[1] - 102) <= 1 && abs(top_left[2] - 153) <= 1);

    /* 剪贴板 / 光标 / 关闭标志 */
    glfwSetClipboardString(win, "FeatherRender Clipboard awa");
    check("剪贴板往返", strcmp(glfwGetClipboardString(win), "FeatherRender Clipboard awa") == 0);
    glfwSetCursorPos(win, 123.5, 45.25);
    double cx = 0, cy = 0;
    glfwGetCursorPos(win, &cx, &cy);
    check("光标位置往返", cx == 123.5 && cy == 45.25);
    check("glfwWindowShouldClose 初始为 0", glfwWindowShouldClose(win) == 0);
    glfwSetWindowShouldClose(win, 1);
    check("glfwSetWindowShouldClose 生效", glfwWindowShouldClose(win) == 1);
    check("glfwGetError 无残留错误", glfwGetError(NULL) == 0);
    check("GLFW 自有入口 stub 调用为 0", fr_glfw_stub_count() == 0);

    /* 写出 PPM 以便查看 */
    FILE *out = fopen(argv[2], "wb");
    if (out) {
        fprintf(out, "P6\n%d %d\n255\n", frame_w, frame_h);
        for (int i = 0; i < frame_w * frame_h; i++) fwrite(rgba + i * 4, 1, 3, out);
        fclose(out);
    }
    free(rgba);

    glfwDestroyWindow(win);
    glfwTerminate();
    printf("%s：%s\n", g_fail == 0 ? "[通过]" : "[失败]", g_fail == 0 ? "假 GLFW 全链路符合 GLFW 3 语义" : "存在失败项");
    return g_fail == 0 ? 0 : 1;
}
