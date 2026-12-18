#!/usr/bin/env python3
"""原版 Minecraft 1.21.8 启动器（FeatherRender 专用）：不用官方启动器，直接按版本 JSON 组 classpath，
把 lwjgl 的 natives 解出来，用 FeatherRender 的假 libglfw.dylib 替换真的 libglfw.dylib，然后 java 启动。

用法：
  python3 tools/mc_launch/launch.py --width 320 --height 180 --backend headless --seconds 20 \
      --dump-dir artifacts/mc/frames --dump-frames 10,60,180

注意：只写 artifacts/mc 下的运行目录，不碰 ~/.minecraftx 里的任何文件。
"""
from __future__ import annotations

import argparse
import json
import os
import shutil
import subprocess
import sys
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
MC_HOME = Path(os.environ.get("MC_HOME", Path.home() / ".minecraftx"))
VERSION = os.environ.get("MC_VERSION", "1.21.8")
JAVA = os.environ.get("MC_JAVA", str(Path.home() / "Documents/jdk21/bin/java"))


def rules_allow(rules, os_name="osx", arch="arm64") -> bool:
    """简化版 Mojang rules 判定：只看 os.name / os.arch。"""
    if not rules:
        return True
    allowed = False
    for r in rules:
        ok = True
        os_rule = r.get("os")
        if os_rule:
            if "name" in os_rule and os_rule["name"] != os_name:
                ok = False
            if "arch" in os_rule:
                want = os_rule["arch"]
                if want in ("x86", "x64", "amd64") and arch != "x64":
                    ok = False
                if want in ("arm64", "aarch64") and arch != "arm64":
                    ok = False
        if ok:
            allowed = r.get("action") == "allow"
    return allowed


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--version-dir", default=str(MC_HOME / "versions" / VERSION))
    ap.add_argument("--run-dir", default=str(ROOT / "artifacts/mc/run"))
    ap.add_argument("--natives-dir", default=str(ROOT / "artifacts/mc/natives"))
    ap.add_argument("--glfw-lib", default=str(ROOT / "src/FeatherRender.Glfw/bin/Release/net10.0/osx-arm64/publish/libglfw.dylib"))
    ap.add_argument("--width", type=int, default=427)
    ap.add_argument("--height", type=int, default=240)
    ap.add_argument("--backend", default="auto", choices=["auto", "headless", "sdl", "cocoa"])
    ap.add_argument("--scale", type=float, default=1.0)
    ap.add_argument("--seconds", type=float, default=0)
    ap.add_argument("--frames", type=int, default=0)
    ap.add_argument("--dump-dir", default="")
    ap.add_argument("--dump-frames", default="")
    ap.add_argument("--dump-every", type=int, default=0)
    ap.add_argument("--disguise", default="")
    ap.add_argument("--timeout", type=float, default=300, help="外部硬超时（秒），兜底防止挂死")
    ap.add_argument("--extra-jvm", action="append", default=[])
    ap.add_argument("--dry-run", action="store_true")
    args = ap.parse_args()

    version_dir = Path(args.version_dir)
    jar = version_dir / f"{VERSION}.jar"
    version_json = json.loads((version_dir / f"{VERSION}.json").read_text())
    libs_dir = MC_HOME / "libraries"
    run_dir = Path(args.run_dir)
    natives_dir = Path(args.natives_dir)
    run_dir.mkdir(parents=True, exist_ok=True)
    if natives_dir.exists():
        shutil.rmtree(natives_dir)
    natives_dir.mkdir(parents=True, exist_ok=True)

    # ---------------- 1. 收集 classpath 与 natives ----------------
    cp = [str(jar)]
    native_jars = []
    for lib in version_json["libraries"]:
        if not rules_allow(lib.get("rules")):
            continue
        name = lib["name"]
        art = lib.get("downloads", {}).get("artifact")
        rel = art["path"] if art else None
        if rel is None:
            group, artifact, ver = name.split(":")[:3]
            classifier = name.split(":")[3] if len(name.split(":")) > 3 else None
            fn = f"{artifact}-{ver}" + (f"-{classifier}" if classifier else "") + ".jar"
            rel = "/".join(group.split(".")) + f"/{artifact}/{ver}/{fn}"
        p = libs_dir / rel
        if not p.exists():
            print(f"[warn] 库不存在，跳过：{rel}", file=sys.stderr)
            continue
        classifier = name.split(":")[3] if name.count(":") >= 3 else ""
        if "natives" in classifier:
            # 只解 arm64 的 natives（x64 的同名 dylib 会互相覆盖，导致 LWJGL 版本/架构不匹配）
            if classifier in ("natives-macos-arm64", "natives-macos-patch"):
                native_jars.append(p)
        else:
            cp.append(str(p))

    print(f"[launch] 库 {len(version_json['libraries'])} 个，classpath {len(cp)} 项，natives jar {len(native_jars)} 个")
    for nj in native_jars:
        with zipfile.ZipFile(nj) as z:
            for member in z.namelist():
                if member.endswith("/") or member.startswith("META-INF"):
                    continue
                base = Path(member).name
                if not (base.endswith(".dylib") or base.endswith(".jnilib") or base == "Tracy_LICENSE"):
                    continue
                (natives_dir / base).write_bytes(z.read(member))
    print(f"[launch] natives 文件：{sorted(p.name for p in natives_dir.rglob('*') if p.is_file())}")

    # 用 FeatherRender 的假 libglfw 替换真 GLFW（这是“冒充”发生的地方）
    glfw_lib = Path(args.glfw_lib)
    if not glfw_lib.exists():
        print(f"[error] 找不到假 libglfw：{glfw_lib}（先发布 FeatherRender.Glfw）", file=sys.stderr)
        return 2
    for real in natives_dir.rglob("libglfw.dylib"):
        real.unlink()
    shutil.copy2(glfw_lib, natives_dir / "libglfw.dylib")
    print(f"[launch] 已用 FeatherRender 假 GLFW 替换：{natives_dir / 'libglfw.dylib'}（{glfw_lib.stat().st_size} 字节）")

    # ---------------- 2. 准备运行目录（options.txt、日志配置） ----------------
    options = run_dir / "options.txt"
    if not options.exists():
        options.write_text("\n".join([
            "version:3465",
            "onboardAccessibility:false",
            "skipMultiplayerWarning:true",
            "joinedFirstServer:true",
            "tutorialStep:none",
            "pauseOnLostFocus:false",
            "renderDistance:2",
            "simulationDistance:5",
            "entityDistanceScaling:0.5",
            "graphicsMode:0",
            "particles:2",
            "entityShadows:false",
            "maxFps:60",
            "enableVsync:false",
            "guiScale:2",
            "fullscreen:false",
            "soundCategory_master:0.0",
            "autoJump:false",
            "chatVisibility:2",
            "narrator:0",
            "glDebugVerbosity:0",
            "lang:en_us",
            "fov:0.0",
        ]) + "\n")

    # ---------------- 3. 参数组装 ----------------
    repl = {
        "${auth_player_name}": "Dev",
        "${version_name}}": VERSION,
        "${version_name}": VERSION,
        "${game_directory}": str(run_dir),
        "${assets_root}": str(MC_HOME / "assets"),
        "${assets_index_name}": version_json["assetIndex"]["id"],
        "${auth_uuid}": "00000000000000000000000000000000",
        "${auth_access_token}": "0",
        "${clientid}": "0",
        "${auth_xuid}": "0",
        "${user_type}": "legacy",
        "${version_type}": "release",
        "${natives_directory}": str(natives_dir),
        "${launcher_name}": "FeatherRender",
        "${launcher_version}": "0.1",
        "${classpath}": os.pathsep.join(cp),
        "${classpath_separator}": os.pathsep,
        "${library_directory}": str(libs_dir),
    }

    def expand(s: str) -> str:
        for k, v in repl.items():
            s = s.replace(k, v)
        return s

    jvm_args: list[str] = []
    for item in version_json["arguments"]["jvm"]:
        if isinstance(item, dict):
            if not rules_allow(item.get("rules")):
                continue
            vals = item["value"] if isinstance(item["value"], list) else [item["value"]]
        else:
            vals = [item]
        jvm_args += [expand(v) for v in vals]

    # -XstartOnFirstThread 必须在最前（macOS AppKit），去重后保留
    # macOS 上 LWJGL 默认直接从系统 OpenGL.framework dlsym GL 函数 —— 必须把 GL 库名指到
    # 我们的假 libglfw（它内置 GL 核心并导出 gl*），GL 调用与窗口/呈现才会共享同一份核心状态。
    stage_glfw = natives_dir / "libglfw.dylib"
    extra_jvm = [
        "-Xmx2G", "-Xms256M",
        f"-Dorg.lwjgl.librarypath={natives_dir}",
        f"-Dorg.lwjgl.opengl.libname={stage_glfw}",
        "-Dorg.lwjgl.system.stackSize=1024",
        *args.extra_jvm,
    ]

    game_args: list[str] = []
    for item in version_json["arguments"]["game"]:
        if isinstance(item, dict):
            # 只处理没有 features 条件或 features 不满足的项（我们不需要 demo/quickplay）
            if not rules_allow(item.get("rules")):
                continue
            continue
        game_args.append(expand(item))
    game_args += ["--width", str(args.width), "--height", str(args.height)]

    log_config = version_json.get("logging", {}).get("client", {}).get("file", {}).get("id")
    if log_config:
        log_file = version_dir / log_config
        if log_file.exists():
            extra_jvm.append(f"-Dlog4j.configurationFile={log_file}")

    cmd = [JAVA, *([a for a in jvm_args if a == "-XstartOnFirstThread"]), *extra_jvm,
           *[a for a in jvm_args if a != "-XstartOnFirstThread"],
           version_json["mainClass"], *game_args]

    env = os.environ.copy()
    env["FR_GLFW_BACKEND"] = args.backend
    env["FR_GLFW_SCALE"] = str(args.scale)
    if args.disguise:
        # GL.Profile.cs 读取的是 FR_RENDERER（预设名 / key=value 清单 / @文件），不是 JVM 属性
        env["FR_RENDERER"] = args.disguise
    if args.seconds > 0:
        env["FR_GLFW_QUIT_AFTER_SECONDS"] = str(args.seconds)
    if args.frames > 0:
        env["FR_GLFW_QUIT_AFTER_FRAMES"] = str(args.frames)
    if args.dump_dir:
        Path(args.dump_dir).mkdir(parents=True, exist_ok=True)
        env["FR_GLFW_DUMP_DIR"] = str(Path(args.dump_dir).resolve())
    if args.dump_frames:
        env["FR_GLFW_DUMP_FRAMES"] = args.dump_frames
    if args.dump_every > 0:
        env["FR_GLFW_DUMP_EVERY"] = str(args.dump_every)
    # 不把开发机上的 Qt/display 变量带进去（无用），保留其余环境
    env.pop("DISPLAY", None)

    print(f"[launch] 后端={args.backend} 缩放={args.scale} 窗口={args.width}x{args.height} 限时={args.seconds or args.frames}")
    print(f"[launch] java={JAVA}")
    if args.dry_run:
        print(" ".join(cmd[:8]), "...", " ".join(cmd[-12:]))
        return 0

    sys.stdout.flush()
    proc = subprocess.Popen(cmd, env=env, cwd=str(run_dir), stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True, errors="replace")
    try:
        out, _ = proc.communicate(timeout=args.timeout if args.timeout > 0 else None)
    except subprocess.TimeoutExpired:
        proc.kill()
        out, _ = proc.communicate()
        print(f"[launch] 外部硬超时 {args.timeout}s，已终止", file=sys.stderr)
    assert out is not None
    print(out, end="" if out.endswith("\n") else "\n")
    print(f"[launch] MC 退出码：{proc.returncode}")
    return proc.returncode


if __name__ == "__main__":
    sys.exit(main())
