// SPDX-License-Identifier: MIT
// 纯 C 测试宿主：把 FeatherRender 编译出的 libGL.dylib 当作 OpenGL 系统库 dlopen 进来，
// 只通过标准 OpenGL 入口（glClear / glShaderSource / glDrawArrays / glReadPixels …）渲染并校验像素。
// 这证明“伪装成 OpenGL”这一层对调用者是透明的——没有任何 FeatherRender 专属头文件或链接。
#include <dlfcn.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <math.h>

typedef unsigned int GLuint; typedef int GLint; typedef int GLsizei; typedef unsigned int GLenum; typedef unsigned char GLboolean;

#define GL_COLOR_BUFFER_BIT 0x00004000
#define GL_VERTEX_SHADER 0x8B31
#define GL_FRAGMENT_SHADER 0x8B30
#define GL_COMPILE_STATUS 0x8B81
#define GL_LINK_STATUS 0x8B82
#define GL_ARRAY_BUFFER 0x8892
#define GL_STATIC_DRAW 0x88E4
#define GL_FLOAT 0x1406
#define GL_TRIANGLES 0x0004
#define GL_RGBA 0x1908
#define GL_UNSIGNED_BYTE 0x1401
#define GL_VENDOR 0x1F00
#define GL_RENDERER 0x1F01
#define GL_VERSION 0x1F02
#define GL_EXTENSIONS 0x1F03

typedef void (*GLDEBUGPROC)(unsigned, unsigned, unsigned, unsigned, int, const char *, const void *);
static int g_debug_hits = 0;
static char g_debug_last[256] = {0};
static void debug_cb(unsigned source, unsigned type, unsigned id, unsigned severity,
                     int length, const char *message, const void *user) {
    (void)source; (void)type; (void)id; (void)severity; (void)user;
    g_debug_hits++;
    snprintf(g_debug_last, sizeof g_debug_last, "%s", message ? message : "");
}

static void *g_lib;
static void *sym(const char *name) {
    void *p = dlsym(g_lib, name);
    if (!p) { fprintf(stderr, "dlsym 失败：%s (%s)\n", name, dlerror()); exit(2); }
    return p;
}

#define W 320
#define H 240

int main(int argc, char **argv) {
    if (argc < 3) { fprintf(stderr, "用法: %s <libGL.dylib> <out.ppm>\n", argv[0]); return 2; }
    g_lib = dlopen(argv[1], RTLD_NOW | RTLD_LOCAL);
    if (!g_lib) { fprintf(stderr, "dlopen 失败：%s\n", dlerror()); return 2; }

    void (*fr_init)(int, int) = sym("fr_gl_initialize");
    int (*fr_report)(char *, int) = sym("fr_gl_stub_report");
    const char *(*glGetString)(GLenum) = sym("glGetString");
    void (*glClearColor)(float, float, float, float) = sym("glClearColor");
    void (*glClear)(GLuint) = sym("glClear");
    GLuint (*glGetError)(void) = sym("glGetError");
    GLuint (*glCreateShader)(GLenum) = sym("glCreateShader");
    void (*glShaderSource)(GLuint, GLsizei, const char *const *, const GLint *) = sym("glShaderSource");
    void (*glCompileShader)(GLuint) = sym("glCompileShader");
    void (*glGetShaderiv)(GLuint, GLenum, GLint *) = sym("glGetShaderiv");
    void (*glGetShaderInfoLog)(GLuint, GLsizei, GLsizei *, char *) = sym("glGetShaderInfoLog");
    GLuint (*glCreateProgram)(void) = sym("glCreateProgram");
    void (*glAttachShader)(GLuint, GLuint) = sym("glAttachShader");
    void (*glLinkProgram)(GLuint) = sym("glLinkProgram");
    void (*glGetProgramiv)(GLuint, GLenum, GLint *) = sym("glGetProgramiv");
    void (*glGetProgramInfoLog)(GLuint, GLsizei, GLsizei *, char *) = sym("glGetProgramInfoLog");
    void (*glUseProgram)(GLuint) = sym("glUseProgram");
    GLint (*glGetUniformLocation)(GLuint, const char *) = sym("glGetUniformLocation");
    void (*glUniform4f)(GLint, float, float, float, float) = sym("glUniform4f");
    void (*glGenVertexArrays)(GLsizei, GLuint *) = sym("glGenVertexArrays");
    void (*glBindVertexArray)(GLuint) = sym("glBindVertexArray");
    void (*glGenBuffers)(GLsizei, GLuint *) = sym("glGenBuffers");
    void (*glBindBuffer)(GLenum, GLuint) = sym("glBindBuffer");
    void (*glBufferData)(GLenum, long, const void *, GLenum) = sym("glBufferData");
    void (*glEnableVertexAttribArray)(GLuint) = sym("glEnableVertexAttribArray");
    void (*glVertexAttribPointer)(GLuint, GLint, GLenum, GLboolean, GLsizei, const void *) = sym("glVertexAttribPointer");
    void (*glDrawArrays)(GLenum, GLint, GLsizei) = sym("glDrawArrays");
    void (*glReadPixels)(GLint, GLint, GLsizei, GLsizei, GLenum, GLenum, void *) = sym("glReadPixels");
    void (*glFinish)(void) = sym("glFinish");
    void (*glClearDepth)(double) = sym("glClearDepth");
    void (*glEnable)(GLenum) = sym("glEnable");
    void (*glViewport)(GLint, GLint, GLsizei, GLsizei) = sym("glViewport");

    fr_init(W, H);
    printf("GL_VENDOR   : %s\n", glGetString(GL_VENDOR));
    printf("GL_RENDERER : %s\n", glGetString(GL_RENDERER));
    printf("GL_VERSION  : %s\n", glGetString(GL_VERSION));

    glViewport(0, 0, W, H);
    glEnable(0x0B71); // GL_DEPTH_TEST
    glClearColor(0.10f, 0.16f, 0.22f, 1.0f);
    glClearDepth(1.0);
    glClear(GL_COLOR_BUFFER_BIT | 0x00000100);

    const char *vs = "#version 330 core\n"
        "layout(location = 0) in vec2 aPos;\n"
        "void main() { gl_Position = vec4(aPos, 0.0, 1.0); }\n";
    const char *fs = "#version 330 core\n"
        "uniform vec4 uColor;\n"
        "out vec4 fragColor;\n"
        "void main() { fragColor = uColor; }\n";

    GLuint v = glCreateShader(GL_VERTEX_SHADER), f = glCreateShader(GL_FRAGMENT_SHADER);
    GLint one = 1, ok = 0; char log[1024] = {0};
    glShaderSource(v, 1, &vs, NULL); glCompileShader(v); glGetShaderiv(v, GL_COMPILE_STATUS, &ok);
    if (!ok) { glGetShaderInfoLog(v, sizeof log, NULL, log); fprintf(stderr, "VS 编译失败: %s\n", log); return 1; }
    glShaderSource(f, 1, &fs, NULL); glCompileShader(f); glGetShaderiv(f, GL_COMPILE_STATUS, &ok);
    if (!ok) { glGetShaderInfoLog(f, sizeof log, NULL, log); fprintf(stderr, "FS 编译失败: %s\n", log); return 1; }
    GLuint prog = glCreateProgram();
    glAttachShader(prog, v); glAttachShader(prog, f); glLinkProgram(prog);
    glGetProgramiv(prog, GL_LINK_STATUS, &ok);
    if (!ok) { glGetProgramInfoLog(prog, sizeof log, NULL, log); fprintf(stderr, "链接失败: %s\n", log); return 1; }
    glUseProgram(prog);
    glUniform4f(glGetUniformLocation(prog, "uColor"), 0.90f, 0.35f, 0.85f, 1.0f);

    /* 覆盖画面左侧的大三角形（右下角留给清屏色） */
    static const float tri[] = { -1.0f, -1.0f,  -0.1f, -1.0f,  -0.55f, 0.9f };
    GLuint vao = 0, vbo = 0;
    glGenVertexArrays(1, &vao); glBindVertexArray(vao);
    glGenBuffers(1, &vbo); glBindBuffer(GL_ARRAY_BUFFER, vbo);
    glBufferData(GL_ARRAY_BUFFER, sizeof tri, tri, GL_STATIC_DRAW);
    glEnableVertexAttribArray(0);
    glVertexAttribPointer(0, 2, GL_FLOAT, 0, 2 * sizeof(float), (const void *)0);
    glDrawArrays(GL_TRIANGLES, 0, 3);
    glFinish();

    unsigned char *px = malloc(W * H * 4);
    glReadPixels(0, 0, W, H, GL_RGBA, GL_UNSIGNED_BYTE, px);
    GLuint err = glGetError();
    if (err != 0) { fprintf(stderr, "GL 错误队列非空: 0x%X\n", err); return 1; }

    const unsigned char *inside = &px[((H / 2) * W + (W / 4)) * 4];
    const unsigned char *outside = &px[((H / 4) * W + (W * 3 / 4)) * 4];
    printf("三角形内像素: (%d,%d,%d,%d)  期望 ≈ (230,89,217,255)\n", inside[0], inside[1], inside[2], inside[3]);
    printf("清屏区像素  : (%d,%d,%d,%d)  期望 ≈ (26,41,56,255)\n", outside[0], outside[1], outside[2], outside[3]);
    int pass = abs(inside[0] - 230) <= 1 && abs(inside[1] - 89) <= 1 && abs(inside[2] - 217) <= 1 &&
               abs(outside[0] - 26) <= 1 && abs(outside[1] - 41) <= 1 && abs(outside[2] - 56) <= 1;
    printf("%s\n", pass ? "[通过] 纯 C 调用者通过 GL ABI 拿到了 FeatherRender 渲染的像素" : "[失败] 像素不符合预期");

    /* ---- Phase 3：直接从 C 侧验证 GL 4.5 core + KHR_debug 导出面 ---- */
    const char *ext = glGetString(GL_EXTENSIONS);
    int ext_ok = ext && strstr(ext, "GL_KHR_debug") != NULL;
    printf("GL_EXTENSIONS  : %s\n", ext ? ext : "(null)");

    void (*glDebugMessageCallback)(GLDEBUGPROC, const void *) = sym("glDebugMessageCallback");
    void (*glDebugMessageInsert)(unsigned, unsigned, unsigned, unsigned, int, const char *) = sym("glDebugMessageInsert");
    glDebugMessageCallback(debug_cb, NULL);
    glDebugMessageInsert(0x824A, 0x8251, 42, 0x9148, -1, "phase3-from-c");
    int debug_ok = g_debug_hits > 0 && strstr(g_debug_last, "phase3-from-c") != NULL;
    printf("%s\n", debug_ok ? "[通过] 纯 C 回调收到 FeatherRender 的 KHR_debug 消息" : "[失败] KHR_debug 回调未触发");

    void (*glCreateBuffers45)(int, unsigned *) = sym("glCreateBuffers");
    void (*glNamedBufferData)(unsigned, long, const void *, unsigned) = sym("glNamedBufferData");
    void (*glGetNamedBufferSubData)(unsigned, long, long, void *) = sym("glGetNamedBufferSubData");
    unsigned dbuf = 0;
    glCreateBuffers45(1, &dbuf);
    unsigned char src4[4] = {7, 8, 9, 10}, got4[4] = {0};
    glNamedBufferData(dbuf, 4, src4, GL_STATIC_DRAW);
    glGetNamedBufferSubData(dbuf, 0, 4, got4);
    int dsa_ok = dbuf != 0 && got4[0]==7 && got4[1]==8 && got4[2]==9 && got4[3]==10;
    printf("%s\n", dsa_ok ? "[通过] 纯 C 调用 DSA 命名缓冲读写一致" : "[失败] DSA 命名缓冲读写不一致");

    if (!ext_ok || !debug_ok || !dsa_ok) pass = 0;

    /* ---- 渲染器伪装档案：任意语言都能通过 fr_gl_disguise 声明“我要伪装成谁” ---- */
    int (*fr_disguise)(const char *) = sym("fr_gl_disguise");
    const char *(*fr_persona)(void) = sym("fr_gl_persona");
    const char *(*fr_disguise_error)(void) = sym("fr_gl_disguise_error");
    const char *(*glGetStringi)(GLenum, unsigned int) = sym("glGetStringi");
    void (*glGetIntegerv)(GLenum, GLint *) = sym("glGetIntegerv");
    printf("默认伪装档案: %s\n", fr_persona());

    int rc = fr_disguise("opengl-4.6");
    GLint maj = 0, mnr = 0, nexts = 0, mask = 0;
    glGetIntegerv(0x821B, &maj); glGetIntegerv(0x821C, &mnr);
    glGetIntegerv(0x821D, &nexts); glGetIntegerv(0x9126, &mask);
    const char *ver46 = glGetString(GL_VERSION);
    const char *ext0 = glGetStringi(GL_EXTENSIONS, 0);
    printf("伪装后档案  : %s\n", fr_persona());
    printf("GL_VERSION  : %s / %d.%d (profile mask=%d, 扩展 %d 个, [0]=%s)\n",
           ver46, maj, mnr, mask, nexts, ext0 ? ext0 : "(null)");
    int preset_ok = rc == 0 && strstr(ver46, "4.6.0") != NULL && maj == 4 && mnr == 6 &&
                    mask == 1 && nexts == 4 && ext0 && strcmp(ext0, "GL_KHR_debug") == 0;
    printf("%s\n", preset_ok ? "[通过] fr_gl_disguise(\"opengl-4.6\")：版本/扩展/glGetStringi 全部随档案切换"
                             : "[失败] 预设伪装未生效");

    /* 自定义身份清单：换厂商 / 渲染器名 / 版本 / 追加扩展（这里用虚构厂商，不冒充真实品牌） */
    const char *manifest =
        "vendor = Acme Graphics\n"
        "renderer = Acme SoftGPU 9000\n"
        "version = 4.6.0 Acme\n"
        "major = 4\n"
        "minor = 6\n"
        "glsl = 4.60 Acme\n"
        "extension = GL_ACME_soft_raster\n";
    rc = fr_disguise(manifest);
    const char *acme_r = glGetString(GL_RENDERER), *acme_v = glGetString(GL_VENDOR);
    GLint nexts2 = 0; glGetIntegerv(0x821D, &nexts2);
    printf("自定义清单  : vendor=%s | renderer=%s | 扩展 %d 个\n", acme_v, acme_r, nexts2);
    int manifest_ok = rc == 0 && strcmp(acme_v, "Acme Graphics") == 0 &&
                      strcmp(acme_r, "Acme SoftGPU 9000") == 0 && nexts2 == 5;
    printf("%s\n", manifest_ok ? "[通过] 清单伪装生效：vendor/renderer/扩展 均被替换"
                               : "[失败] 清单伪装未生效");

    int bad_ok = fr_disguise("opengl-4.7") != 0 && strlen(fr_disguise_error()) > 0;
    printf("%s\n", bad_ok ? "[通过] 未知目标被拒绝且原因可取（fr_gl_disguise_error）"
                          : "[失败] 未知目标没有被拒绝");

    rc = fr_disguise("featherrender");
    const char *back = glGetString(GL_VERSION);
    GLint maj2 = 0, mnr2 = 0;
    glGetIntegerv(0x821B, &maj2); glGetIntegerv(0x821C, &mnr2);
    int reset_ok = rc == 0 && strstr(back, "4.5.0") != NULL && maj2 == 4 && mnr2 == 5;
    printf("%s\n", reset_ok ? "[通过] fr_gl_disguise(\"featherrender\") 恢复如实自报 4.5.0"
                            : "[失败] 恢复默认伪装失败");

    if (!preset_ok || !manifest_ok || !bad_ok || !reset_ok) pass = 0;

    FILE *out = fopen(argv[2], "wb");
    fprintf(out, "P6\n%d %d\n255\n", W, H);
    for (int y = H - 1; y >= 0; y--)
        for (int x = 0; x < W; x++) fwrite(&px[(y * W + x) * 4], 1, 3, out);
    fclose(out);
    free(px);

    char report[4096] = {0};
    int rn = fr_report(report, sizeof report - 1);
    printf("stub 调用统计（%d 字节）:\n%s", rn, rn ? report : "  (无)\n");
    return pass ? 0 : 1;
}
