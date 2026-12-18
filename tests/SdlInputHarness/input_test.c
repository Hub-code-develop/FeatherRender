// 验证 SDL 事件 → 假 GLFW 的 GLFW 回调链：
// dlopen 假 libglfw（内部加载系统 SDL2），注册 GLFW key/mouse 回调，
// 再用系统 SDL2 的 SDL_PushEvent 推事件，glfwPollEvents 后检查回调是否被触发。
#include <dlfcn.h>
#include <stdio.h>
#include <string.h>
#include <stdlib.h>

typedef int (*fn_glfwInit_t)(void);
typedef void* (*fn_glfwCreateWindow_t)(int,int,const char*,void*,void*);
typedef void* (*fn_glfwSetKeyCallback_t)(void*, void*);
typedef void* (*fn_glfwSetMouseButtonCallback_t)(void* , void*);
typedef void* (*fn_glfwSetCursorPosCallback_t)(void*, void*);
typedef void (*fn_glfwPollEvents_t)(void);
typedef void (*fn_glfwTerminate_t)(void);

static int g_key_fired = 0, g_mouse_fired = 0, g_cursor_fired = 0;
static int g_last_key = -1, g_last_action = -1, g_last_button = -1;
static void on_key(void* w,int key,int sc,int action,int mods){ g_key_fired=1; g_last_key=key; g_last_action=action; }
static void on_mouse(void* w,int btn,int action,int mods){ g_mouse_fired=1; g_last_button=btn; }
static void on_cursor(void* w,double x,double y){ g_cursor_fired=1; }

// SDL2 函数
typedef int (*fn_SDL_PushEvent_t)(void*);
typedef int (*fn_SDL_InitSubSystem_t)(unsigned int);

int main(int argc, char** argv){
  const char *fr = argc > 1 ? argv[1] : "libglfw.dylib";
  const char *sdlpath = argc > 2 ? argv[2] : "/opt/homebrew/lib/libSDL2.dylib";
  void *h = dlopen(fr, RTLD_NOW|RTLD_GLOBAL);
  if(!h){ printf("dlopen fake glfw FAIL: %s\n", dlerror()); return 1; }
  printf("fake glfw loaded\n");

  fn_glfwInit_t gi = (fn_glfwInit_t)dlsym(h,"glfwInit");
  fn_glfwCreateWindow_t gc = (fn_glfwCreateWindow_t)dlsym(h,"glfwCreateWindow");
  fn_glfwSetKeyCallback_t sk = (fn_glfwSetKeyCallback_t)dlsym(h,"glfwSetKeyCallback");
  fn_glfwSetMouseButtonCallback_t sm = (fn_glfwSetMouseButtonCallback_t)dlsym(h,"glfwSetMouseButtonCallback");
  fn_glfwSetCursorPosCallback_t scb = (fn_glfwSetCursorPosCallback_t)dlsym(h,"glfwSetCursorPosCallback");
  fn_glfwPollEvents_t pe = (fn_glfwPollEvents_t)dlsym(h,"glfwPollEvents");
  fn_glfwTerminate_t gt = (fn_glfwTerminate_t)dlsym(h,"glfwTerminate");
  if(!gi||!gc||!sk||!sm||!scb||!pe||!gt){ printf("dlsym glfw FAIL\n"); return 2; }

  // 系统 SDL2（假库内部也加载它，dyld 会复用同一镜像 → 共享事件队列）
  void *sdl = dlopen(sdlpath, RTLD_NOW|RTLD_GLOBAL);
  if(!sdl){ printf("dlopen SDL2 FAIL: %s\n", dlerror()); return 3; }
  fn_SDL_PushEvent_t push = (fn_SDL_PushEvent_t)dlsym(sdl,"SDL_PushEvent");
  if(!push){ printf("dlsym SDL_PushEvent FAIL\n"); return 4; }
  printf("SDL2 loaded, SDL_PushEvent=%p\n",(void*)push);

  gi();
  void *w = gc(320,180,"input-test",NULL,NULL);
  if(!w){ printf("CreateWindow FAIL\n"); return 5; }
  sk(w,on_key); sm(w,on_mouse); scb(w,on_cursor);
  printf("window created, callbacks registered\n");

  // 构造 SDL_Event（56 字节）推入。offset 来自实测 ABI。
  unsigned char ev[56];
  // SDL_KEYDOWN: type=0x300 @0, windowID @8, state @12 (SDL_PRESSED=1), keysym @16, sym @16+4
  memset(ev,0,sizeof(ev));
  *(unsigned int*)(ev+0)=0x300;       // SDL_KEYDOWN
  *(int*)(ev+8)=1;                     // windowID（假库会按缓存 id 匹配；1 通常匹配第一个窗口）
  ev[12]=1;                            // SDL_PRESSED
  *(int*)(ev+16+4)=97;                 // SDLK_a
  int r1=push(ev);
  printf("pushed SDL_KEYDOWN(a) -> SDL_PushEvent=%d\n",r1);

  // SDL_MOUSEBUTTONDOWN: type=0x401 @0, windowID @8, button @16 (1=左), state @17
  memset(ev,0,sizeof(ev));
  *(unsigned int*)(ev+0)=0x401;
  *(int*)(ev+8)=1;
  ev[16]=1; ev[17]=1;
  int r2=push(ev);
  printf("pushed SDL_MOUSEBUTTONDOWN(left) -> SDL_PushEvent=%d\n",r2);

  // SDL_MOUSEMOTION: type=0x400 @0, windowID @8, x @20, y @24
  memset(ev,0,sizeof(ev));
  *(unsigned int*)(ev+0)=0x400;
  *(int*)(ev+8)=1;
  *(int*)(ev+20)=42; *(int*)(ev+24)=99;
  int r3=push(ev);
  printf("pushed SDL_MOUSEMOTION(42,99) -> SDL_PushEvent=%d\n",r3);

  pe(); // glfwPollEvents：假库应从 SDL 队列读到事件并触发回调

  printf("--- results ---\n");
  printf("key callback fired=%d key=%d (expect 65=GLFW_KEY_A) action=%d (expect 1=PRESS)\n", g_key_fired,g_last_key,g_last_action);
  printf("mouse callback fired=%d button=%d (expect 0=GLFW left)\n", g_mouse_fired,g_last_button);
  printf("cursor callback fired=%d\n", g_cursor_fired);
  int ok = g_key_fired && g_last_key==65 && g_last_action==1 &&
           g_mouse_fired && g_last_button==0 && g_cursor_fired;
  printf("%s\n", ok ? "[PASS] SDL 事件成功翻译成 GLFW 回调，UI 可交互" : "[FAIL] 事件链未打通");
  gt();
  return ok?0:6;
}
