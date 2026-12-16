#!/usr/bin/env bash
# 发布 libGL，然后依次用 Python / Rust / Java 三个“非 C#、非 MC”的调用者加载它：
# 每个语言都只靠标准 GL 入口画同一个三角形并校验像素，再验证 fr_gl_disguise 伪装档案。
set -euo pipefail
cd "$(dirname "$0")/../.."

if [ -z "${DOTNET:-}" ]; then
  if [ -x "$HOME/dotnet11x64/dotnet" ] && [ "$(uname -s)" = "Darwin" ]; then DOTNET="$HOME/dotnet11x64/dotnet"; else DOTNET="dotnet"; fi
fi
case "$(uname -s)-$(uname -m)" in
  Darwin-arm64) RID=osx-arm64; LIB=libGL.dylib ;;
  Darwin-x86_64) RID=osx-x64; LIB=libGL.dylib ;;
  Linux-x86_64) RID=linux-x64; LIB=libGL.so ;;
  Linux-aarch64) RID=linux-arm64; LIB=libGL.so ;;
  *) echo "不支持的平台"; exit 1 ;;
esac

"$DOTNET" publish src/FeatherRender.Native/FeatherRender.Native.csproj -c Release -r "$RID" -v q >/dev/null
GL_LIB="$PWD/src/FeatherRender.Native/bin/Release/net10.0/$RID/publish/$LIB"
OUT="$PWD/artifacts/polyglot"
mkdir -p "$OUT"

ran=""
fail=0

echo "=============== Python (ctypes) ==============="
if command -v python3 >/dev/null 2>&1; then
  python3 samples/polyglot/python/gl_triangle.py "$GL_LIB" || fail=1
  ran="$ran Python"
else
  echo "[跳过] 未找到 python3"
fi

echo
echo "=============== Rust (dlopen FFI，零 crate) ==============="
if command -v rustc >/dev/null 2>&1; then
  rustc -O --edition 2021 samples/polyglot/rust/gl_triangle.rs -o "$OUT/rust_triangle" \
    && "$OUT/rust_triangle" "$GL_LIB" || fail=1
  ran="$ran Rust"
else
  echo "[跳过] 未找到 rustc"
fi

echo
echo "=============== Java (JDK 21 FFM) ==============="
JAVAC="$(command -v javac || true)"
JAVA="$(command -v java || true)"
if [ -z "$JAVAC" ] && [ -x "$HOME/Documents/jdk21/bin/javac" ]; then
  JAVAC="$HOME/Documents/jdk21/bin/javac"
  JAVA="$HOME/Documents/jdk21/bin/java"
fi
if [ -n "$JAVAC" ]; then
  mkdir -p "$OUT/java-classes"
  "$JAVAC" --enable-preview --release 21 -d "$OUT/java-classes" samples/polyglot/java/PolyglotDemo.java 2>/dev/null \
    && "$JAVA" --enable-preview --enable-native-access=ALL-UNNAMED -cp "$OUT/java-classes" PolyglotDemo "$GL_LIB" || fail=1
  ran="$ran Java"
else
  echo "[跳过] 未找到 JDK 21+"
fi

echo
echo "多语言调用者：${ran# }；失败=$fail"
exit $fail
