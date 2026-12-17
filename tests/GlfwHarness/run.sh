#!/usr/bin/env bash
# 构建 FeatherRender.Glfw（假 GLFW）+ FeatherRender.Native（假 libGL），用纯 C 宿主 dlopen 验证全链路。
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

"$DOTNET" publish src/FeatherRender.Glfw/FeatherRender.Glfw.csproj -c Release -r "$RID" -v q >/dev/null

GLFW_PUB="src/FeatherRender.Glfw/bin/Release/net10.0/$RID/publish"
STAGE=artifacts/glfwharness/libs
rm -rf "$STAGE" && mkdir -p "$STAGE"
cp "$GLFW_PUB/libglfw.$DYLIB" "$STAGE/"

clang -O2 tests/GlfwHarness/harness.c -o artifacts/glfwharness/harness -ldl
FR_GLFW_BACKEND=headless FR_GLFW_HEADLESS=1 ./artifacts/glfwharness/harness "$PWD/$STAGE/libglfw.$DYLIB" artifacts/glfwharness/frame.ppm
