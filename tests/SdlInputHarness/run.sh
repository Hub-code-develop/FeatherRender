#!/usr/bin/env bash
# 验证 SDL2 软件后端的「SDL 事件 → GLFW 回调」交互链：
# dlopen 假 libglfw（内部加载系统 SDL2 软件渲染），注册 GLFW 键鼠回调，
# 用系统 SDL2 的 SDL_PushEvent 推入键盘/鼠标/光标事件，glfwPollEvents 后检查回调被触发。
# 若系统没有 SDL2 则跳过（FR 核心零依赖，SDL 是可选宿主层）。
set -euo pipefail
cd "$(dirname "$0")/../.."
if [ -z "${DOTNET:-}" ]; then
  if [ -x "$HOME/dotnet11x64/dotnet" ] && [ "$(uname -s)" = "Darwin" ]; then DOTNET="$HOME/dotnet11x64/dotnet"; else DOTNET="dotnet"; fi
fi
case "$(uname -s)-$(uname -m)" in
  Darwin-arm64) RID=osx-arm64; DYLIB=dylib ;;
  Darwin-x86_64) RID=osx-x64; DYLIB=dylib ;;
  Linux-x86_64) RID=linux-x64; DYLIB=so ;;
  Linux-aarch64) RID=linux-arm64; DYLIB=so ;;
  *) echo "不支持的平台"; exit 1 ;;
esac

# 定位系统 SDL2（找不到则跳过）
SDL2_PATH=""
for c in /opt/homebrew/lib/libSDL2.dylib /usr/local/lib/libSDL2.dylib \
         /usr/lib/x86_64-linux-gnu/libSDL2.so /usr/lib/aarch64-linux-gnu/libSDL2.so \
         libSDL2.dylib libSDL2.so; do
  if [ -e "$c" ] || ldconfig -p 2>/dev/null | grep -q "$(basename "$c")" 2>/dev/null; then
    SDL2_PATH="$c"; break
  fi
done
if [ -z "$SDL2_PATH" ]; then
  echo "[跳过] 未找到系统 SDL2；SDL 宿主层为可选依赖，核心零影响"
  exit 0
fi
echo "SDL2: $SDL2_PATH"

"$DOTNET" publish src/FeatherRender.Glfw/FeatherRender.Glfw.csproj -c Release -r "$RID" -v q >/dev/null
GLFW_PUB="src/FeatherRender.Glfw/bin/Release/net10.0/$RID/publish"
STAGE=artifacts/sdlinput/libs
rm -rf "$STAGE" && mkdir -p "$STAGE"
cp "$GLFW_PUB/libglfw.$DYLIB" "$STAGE/"

clang -O2 tests/SdlInputHarness/input_test.c -o artifacts/sdlinput/input_test -ldl
FR_GLFW_BACKEND=sdl ./artifacts/sdlinput/input_test "$PWD/$STAGE/libglfw.$DYLIB" "$SDL2_PATH"
