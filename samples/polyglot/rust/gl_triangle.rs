// SPDX-License-Identifier: MIT
//! Rust 调用者：不依赖任何 crate（只有 std + 手写 dlopen FFI），把 FeatherRender 的 libGL 当系统 OpenGL 加载。
//!
//! 用法： rustc -O --edition 2021 samples/polyglot/rust/gl_triangle.rs -o rust_triangle && ./rust_triangle <libGL.dylib>
//!
//! 做的事和 C / Python 示例一致：标准 GL 调用画三角形 → 读像素校验 → fr_gl_disguise 切换伪装档案校验。

use std::ffi::{CStr, CString};
use std::os::raw::{c_char, c_int, c_uint, c_void};

const RTLD_NOW: c_int = 2;

#[cfg_attr(target_os = "linux", link(name = "dl"))]
extern "C" {
    fn dlopen(filename: *const c_char, flag: c_int) -> *mut c_void;
    fn dlsym(handle: *mut c_void, symbol: *const c_char) -> *mut c_void;
    fn dlerror() -> *mut c_char;
}

const W: usize = 320;
const H: usize = 240;

const GL_DEPTH_BUFFER_BIT: c_uint = 0x0100;
const GL_COLOR_BUFFER_BIT: c_uint = 0x4000;
const GL_DEPTH_TEST: c_uint = 0x0B71;
const GL_VERTEX_SHADER: c_uint = 0x8B31;
const GL_FRAGMENT_SHADER: c_uint = 0x8B30;
const GL_COMPILE_STATUS: c_uint = 0x8B81;
const GL_LINK_STATUS: c_uint = 0x8B82;
const GL_ARRAY_BUFFER: c_uint = 0x8892;
const GL_STATIC_DRAW: c_uint = 0x88E4;
const GL_FLOAT: c_uint = 0x1406;
const GL_TRIANGLES: c_uint = 0x0004;
const GL_RGBA: c_uint = 0x1908;
const GL_UNSIGNED_BYTE: c_uint = 0x1401;
const GL_VENDOR: c_uint = 0x1F00;
const GL_RENDERER: c_uint = 0x1F01;
const GL_VERSION: c_uint = 0x1F02;
const GL_EXTENSIONS: c_uint = 0x1F03;
const GL_MAJOR_VERSION: c_uint = 0x821B;
const GL_MINOR_VERSION: c_uint = 0x821C;
const GL_NUM_EXTENSIONS: c_uint = 0x821D;
const GL_CONTEXT_PROFILE_MASK: c_uint = 0x9126;

static VS: &[u8] = b"#version 330 core\n\
layout(location = 0) in vec2 aPos;\n\
void main() { gl_Position = vec4(aPos, 0.0, 1.0); }\n\0";
static FS: &[u8] = b"#version 330 core\n\
uniform vec4 uColor;\n\
out vec4 fragColor;\n\
void main() { fragColor = uColor; }\n\0";

type FrInit = unsafe extern "C" fn(c_int, c_int);
type FrDisguise = unsafe extern "C" fn(*const c_char) -> c_int;
type FrPersona = unsafe extern "C" fn() -> *const c_char;
type GlGetString = unsafe extern "C" fn(c_uint) -> *const c_char;
type GlGetStringi = unsafe extern "C" fn(c_uint, c_uint) -> *const c_char;
type GlGetError = unsafe extern "C" fn() -> c_uint;
type GlViewport = unsafe extern "C" fn(c_int, c_int, c_int, c_int);
type GlEnable = unsafe extern "C" fn(c_uint);
type GlClearColor = unsafe extern "C" fn(f32, f32, f32, f32);
type GlClearDepth = unsafe extern "C" fn(f64);
type GlClear = unsafe extern "C" fn(c_uint);
type GlCreateShader = unsafe extern "C" fn(c_uint) -> c_uint;
type GlShaderSource = unsafe extern "C" fn(c_uint, c_int, *const *const c_char, *const c_int);
type GlCompileShader = unsafe extern "C" fn(c_uint);
type GlGetShaderiv = unsafe extern "C" fn(c_uint, c_uint, *mut c_int);
type GlGetShaderInfoLog = unsafe extern "C" fn(c_uint, c_int, *mut c_int, *mut c_char);
type GlCreateProgram = unsafe extern "C" fn() -> c_uint;
type GlAttachShader = unsafe extern "C" fn(c_uint, c_uint);
type GlLinkProgram = unsafe extern "C" fn(c_uint);
type GlGetProgramiv = unsafe extern "C" fn(c_uint, c_uint, *mut c_int);
type GlUseProgram = unsafe extern "C" fn(c_uint);
type GlGetUniformLocation = unsafe extern "C" fn(c_uint, *const c_char) -> c_int;
type GlUniform4f = unsafe extern "C" fn(c_int, f32, f32, f32, f32);
type GlGenVertexArrays = unsafe extern "C" fn(c_int, *mut c_uint);
type GlBindVertexArray = unsafe extern "C" fn(c_uint);
type GlGenBuffers = unsafe extern "C" fn(c_int, *mut c_uint);
type GlBindBuffer = unsafe extern "C" fn(c_uint, c_uint);
type GlBufferData = unsafe extern "C" fn(c_uint, isize, *const c_void, c_uint);
type GlEnableVertexAttribArray = unsafe extern "C" fn(c_uint);
type GlVertexAttribPointer =
    unsafe extern "C" fn(c_uint, c_int, c_uint, u8, c_int, *const c_void);
type GlDrawArrays = unsafe extern "C" fn(c_uint, c_int, c_int);
type GlFinish = unsafe extern "C" fn();
type GlReadPixels =
    unsafe extern "C" fn(c_int, c_int, c_int, c_int, c_uint, c_uint, *mut c_void);
type GlGetIntegerv = unsafe extern "C" fn(c_uint, *mut c_int);

unsafe fn sym<T: Copy>(lib: *mut c_void, name: &str) -> T {
    let c = CString::new(name).unwrap();
    let p = dlsym(lib, c.as_ptr());
    if p.is_null() {
        let e = dlerror();
        let msg = if e.is_null() {
            String::from("?")
        } else {
            CStr::from_ptr(e).to_string_lossy().into_owned()
        };
        panic!("dlsym({}) 失败：{}", name, msg);
    }
    std::mem::transmute_copy(&p)
}

unsafe fn text(p: *const c_char) -> String {
    if p.is_null() {
        String::new()
    } else {
        CStr::from_ptr(p).to_string_lossy().into_owned()
    }
}

unsafe fn compile_shader(create: GlCreateShader, source: GlShaderSource, compile: GlCompileShader,
                         get_iv: GlGetShaderiv, get_log: GlGetShaderInfoLog, kind: c_uint, src: &[u8]) -> c_uint {
    let sh = create(kind);
    let ptrs = [src.as_ptr() as *const c_char];
    source(sh, 1, ptrs.as_ptr(), std::ptr::null());
    compile(sh);
    let mut ok: c_int = 0;
    get_iv(sh, GL_COMPILE_STATUS, &mut ok);
    if ok == 0 {
        let mut log = [0 as c_char; 1024];
        get_log(sh, 1024, std::ptr::null_mut(), log.as_mut_ptr());
        panic!("shader 编译失败：{}", text(log.as_ptr()));
    }
    sh
}

unsafe fn run(lib: *mut c_void) -> bool {
    let fr_init: FrInit = sym(lib, "fr_gl_initialize");
    let fr_disguise: FrDisguise = sym(lib, "fr_gl_disguise");
    let fr_persona: FrPersona = sym(lib, "fr_gl_persona");
    let get_string: GlGetString = sym(lib, "glGetString");
    let get_string_i: GlGetStringi = sym(lib, "glGetStringi");
    let get_error: GlGetError = sym(lib, "glGetError");
    let viewport: GlViewport = sym(lib, "glViewport");
    let enable: GlEnable = sym(lib, "glEnable");
    let clear_color: GlClearColor = sym(lib, "glClearColor");
    let clear_depth: GlClearDepth = sym(lib, "glClearDepth");
    let clear: GlClear = sym(lib, "glClear");
    let create_shader: GlCreateShader = sym(lib, "glCreateShader");
    let shader_source: GlShaderSource = sym(lib, "glShaderSource");
    let compile_shader_fn: GlCompileShader = sym(lib, "glCompileShader");
    let get_shader_iv: GlGetShaderiv = sym(lib, "glGetShaderiv");
    let get_shader_log: GlGetShaderInfoLog = sym(lib, "glGetShaderInfoLog");
    let create_program: GlCreateProgram = sym(lib, "glCreateProgram");
    let attach_shader: GlAttachShader = sym(lib, "glAttachShader");
    let link_program: GlLinkProgram = sym(lib, "glLinkProgram");
    let get_program_iv: GlGetProgramiv = sym(lib, "glGetProgramiv");
    let use_program: GlUseProgram = sym(lib, "glUseProgram");
    let get_uniform_location: GlGetUniformLocation = sym(lib, "glGetUniformLocation");
    let uniform4f: GlUniform4f = sym(lib, "glUniform4f");
    let gen_vaos: GlGenVertexArrays = sym(lib, "glGenVertexArrays");
    let bind_vao: GlBindVertexArray = sym(lib, "glBindVertexArray");
    let gen_buffers: GlGenBuffers = sym(lib, "glGenBuffers");
    let bind_buffer: GlBindBuffer = sym(lib, "glBindBuffer");
    let buffer_data: GlBufferData = sym(lib, "glBufferData");
    let enable_attrib: GlEnableVertexAttribArray = sym(lib, "glEnableVertexAttribArray");
    let attrib_pointer: GlVertexAttribPointer = sym(lib, "glVertexAttribPointer");
    let draw_arrays: GlDrawArrays = sym(lib, "glDrawArrays");
    let finish: GlFinish = sym(lib, "glFinish");
    let read_pixels: GlReadPixels = sym(lib, "glReadPixels");
    let get_integerv: GlGetIntegerv = sym(lib, "glGetIntegerv");

    let mut failures = 0u32;

    // ---- 1. 标准 GL 调用画三角形
    fr_init(W as c_int, H as c_int);
    println!("GL_VENDOR   : {}", text(get_string(GL_VENDOR)));
    println!("GL_RENDERER : {}", text(get_string(GL_RENDERER)));
    println!("GL_VERSION  : {}", text(get_string(GL_VERSION)));

    viewport(0, 0, W as c_int, H as c_int);
    enable(GL_DEPTH_TEST);
    clear_color(0.10, 0.16, 0.22, 1.0);
    clear_depth(1.0);
    clear(GL_COLOR_BUFFER_BIT | GL_DEPTH_BUFFER_BIT);

    let vs = compile_shader(create_shader, shader_source, compile_shader_fn, get_shader_iv, get_shader_log, GL_VERTEX_SHADER, VS);
    let fs = compile_shader(create_shader, shader_source, compile_shader_fn, get_shader_iv, get_shader_log, GL_FRAGMENT_SHADER, FS);
    let prog = create_program();
    attach_shader(prog, vs);
    attach_shader(prog, fs);
    link_program(prog);
    let mut ok: c_int = 0;
    get_program_iv(prog, GL_LINK_STATUS, &mut ok);
    if ok == 0 {
        println!("[失败] 程序链接失败");
        return false;
    }
    use_program(prog);
    uniform4f(get_uniform_location(prog, b"uColor\0".as_ptr() as *const c_char), 0.90, 0.35, 0.85, 1.0);

    let tri: [f32; 6] = [-1.0, -1.0, -0.1, -1.0, -0.55, 0.9];
    let mut vao: c_uint = 0;
    let mut vbo: c_uint = 0;
    gen_vaos(1, &mut vao);
    bind_vao(vao);
    gen_buffers(1, &mut vbo);
    bind_buffer(GL_ARRAY_BUFFER, vbo);
    buffer_data(GL_ARRAY_BUFFER, std::mem::size_of_val(&tri) as isize, tri.as_ptr() as *const c_void, GL_STATIC_DRAW);
    enable_attrib(0);
    attrib_pointer(0, 2, GL_FLOAT, 0, 2 * std::mem::size_of::<f32>() as c_int, std::ptr::null());
    draw_arrays(GL_TRIANGLES, 0, 3);
    finish();

    let mut px = vec![0u8; W * H * 4];
    read_pixels(0, 0, W as c_int, H as c_int, GL_RGBA, GL_UNSIGNED_BYTE, px.as_mut_ptr() as *mut c_void);
    let err = get_error();
    let pi = (H / 2 * W + W / 4) * 4;
    let po = (H / 4 * W + W * 3 / 4) * 4;
    let inside = &px[pi..pi + 4];
    let outside = &px[po..po + 4];
    println!("三角形内像素: {:?}  期望 ≈ (230, 89, 217, 255)", inside);
    println!("清屏区像素  : {:?}  期望 ≈ (26, 41, 56, 255)", outside);
    let ok_px = err == 0
        && (inside[0] as i32 - 230).abs() <= 1 && (inside[1] as i32 - 89).abs() <= 1 && (inside[2] as i32 - 217).abs() <= 1
        && (outside[0] as i32 - 26).abs() <= 1 && (outside[1] as i32 - 41).abs() <= 1 && (outside[2] as i32 - 56).abs() <= 1;
    if ok_px { println!("[通过] Rust dlopen 调用者拿到了 FeatherRender 渲染的像素"); } else { println!("[失败] 像素不符合预期"); failures += 1; }

    // ---- 2. 伪装档案
    println!("默认伪装档案: {}", text(fr_persona()));
    let target = CString::new("opengl-4.6").unwrap();
    let rc = fr_disguise(target.as_ptr());
    let (mut maj, mut mnr, mut nexts, mut mask): (c_int, c_int, c_int, c_int) = (0, 0, 0, 0);
    get_integerv(GL_MAJOR_VERSION, &mut maj);
    get_integerv(GL_MINOR_VERSION, &mut mnr);
    get_integerv(GL_NUM_EXTENSIONS, &mut nexts);
    get_integerv(GL_CONTEXT_PROFILE_MASK, &mut mask);
    let ver = text(get_string(GL_VERSION));
    let ext0 = text(get_string_i(GL_EXTENSIONS, 0));
    println!("伪装后档案  : {}", text(fr_persona()));
    println!("GL_VERSION  : {} / {}.{} (mask={}, 扩展 {} 个, [0]={})", ver, maj, mnr, mask, nexts, ext0);
    if rc == 0 && ver.contains("4.6.0") && maj == 4 && mnr == 6 && mask == 1 && nexts == 4 && ext0 == "GL_KHR_debug" {
        println!("[通过] fr_gl_disguise(\"opengl-4.6\") 在 Rust 侧同样生效");
    } else {
        println!("[失败] 预设伪装未生效");
        failures += 1;
    }

    let manifest = CString::new("vendor = Acme Graphics\nrenderer = Acme SoftGPU 9000\nversion = 4.6.0 Acme\nmajor = 4; minor = 6\nextension = GL_ACME_soft_raster\n").unwrap();
    let rc = fr_disguise(manifest.as_ptr());
    if rc == 0 && text(get_string(GL_VENDOR)) == "Acme Graphics" && text(get_string(GL_RENDERER)) == "Acme SoftGPU 9000" {
        println!("[通过] 自定义清单伪装：vendor / renderer 被替换");
    } else {
        println!("[失败] 清单伪装未生效");
        failures += 1;
    }
    let back = CString::new("featherrender").unwrap();
    fr_disguise(back.as_ptr());
    if text(get_string(GL_VERSION)) == "4.5.0 FeatherRender" {
        println!("[通过] fr_gl_disguise(\"featherrender\") 恢复如实自报 4.5.0");
    } else {
        println!("[失败] 恢复默认伪装失败");
        failures += 1;
    }

    println!("[{}] Rust (dlopen) 多语言验证：{} 项失败", if failures == 0 { "通过" } else { "失败" }, failures);
    failures == 0
}

fn main() {
    let args: Vec<String> = std::env::args().collect();
    let lib_path = args.get(1).cloned().or_else(|| std::env::var("FR_LIB").ok()).unwrap_or_default();
    if lib_path.is_empty() {
        eprintln!("用法: {} <libGL.dylib>（或设置 FR_LIB）", args[0]);
        std::process::exit(2);
    }
    let c_path = CString::new(lib_path).unwrap();
    let lib = unsafe { dlopen(c_path.as_ptr(), RTLD_NOW) };
    if lib.is_null() {
        eprintln!("dlopen 失败：{}", unsafe { text(dlerror()) });
        std::process::exit(2);
    }
    let ok = unsafe { run(lib) };
    std::process::exit(if ok { 0 } else { 1 });
}
