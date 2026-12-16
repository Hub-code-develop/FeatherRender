#!/usr/bin/env bash
# FeatherRender 字节码劫持演示：
#   1) 从 gl.xml 生成 GLBridge.java + fr_bridge_jni.c，编成 agent jar 和 libfrhijack 原生库；
#   2) 编一个“只 import org.lwjgl.opengl.GL*C”的 Victim（连同同名替身类，没有任何真实 LWJGL）；
#   3) 直接跑 Victim → 预期失败（UnsatisfiedLinkError）；
#   4) 挂上 -javaagent:fr-hijack-agent.jar 再跑 → 类加载期重写字节码，绘制交给 FeatherRender。
set -euo pipefail
cd "$(dirname "$0")/../.."
HIJACK=tools/hijack
BUILD="$PWD/$HIJACK/build"
GEN="$PWD/$HIJACK/generated"
XML="${GL_XML:-$PWD/../byta/registry/gl.xml}"

if [ -z "${DOTNET:-}" ]; then
  if [ -x "$HOME/dotnet11x64/dotnet" ] && [ "$(uname -s)" = "Darwin" ]; then DOTNET="$HOME/dotnet11x64/dotnet"; else DOTNET="dotnet"; fi
fi
case "$(uname -s)-$(uname -m)" in
  Darwin-arm64) RID=osx-arm64; LIB=libGL.dylib; JNI_SUB=darwin ;;
  Darwin-x86_64) RID=osx-x64; LIB=libGL.dylib; JNI_SUB=darwin ;;
  Linux-x86_64) RID=linux-x64; LIB=libGL.so; JNI_SUB=linux ;;
  Linux-aarch64) RID=linux-arm64; LIB=libGL.so; JNI_SUB=linux ;;
  *) echo "不支持的平台"; exit 1 ;;
esac

# ---- 工具链定位
JAVAC="$(command -v javac || true)"; JAVA="$(command -v java || true)"; JAR="$(command -v jar || true)"
if [ -z "$JAVAC" ] && [ -x "$HOME/Documents/jdk21/bin/javac" ]; then
  JAVAC="$HOME/Documents/jdk21/bin/javac"; JAVA="$HOME/Documents/jdk21/bin/java"; JAR="$HOME/Documents/jdk21/bin/jar"
fi
if [ -z "$JAVAC" ] || [ ! -x "$JAVAC" ]; then echo "[跳过] 未找到 JDK（需要 javac/java/jar）"; exit 0; fi

find_jni_include() {
  local cand
  for cand in \
    "${JAVA_HOME:-}/include" \
    "$HOME/Documents/jdk21/include" \
    "$HOME/Documents/jdks/amazon-corretto-25.jdk/Contents/Home/include" \
    "/opt/homebrew/opt/openjdk/libexec/openjdk.jdk/Contents/Home/include" \
    "/opt/homebrew/opt/openjdk@25/libexec/openjdk.jdk/Contents/Home/include" \
    "/opt/homebrew/opt/openjdk@17/libexec/openjdk.jdk/Contents/Home/include" \
    "$(ls -d "$HOME"/Documents/jdks/*/Contents/Home/include 2>/dev/null | head -1)"; do
    if [ -n "$cand" ] && [ -f "$cand/jni.h" ] && [ -d "$cand/$JNI_SUB" ]; then echo "$cand"; return 0; fi
  done
  return 1
}
JNI_INC="$(find_jni_include || true)"
if [ -z "$JNI_INC" ]; then echo "[跳过] 未找到 jni.h（需要任意一个 JDK 的 include 目录）"; exit 0; fi

mkdir -p "$BUILD/agent-classes" "$BUILD/victim-classes"

# ---- 0) FeatherRender 的伪造 libGL
"$DOTNET" publish src/FeatherRender.Native/FeatherRender.Native.csproj -c Release -r "$RID" -v q >/dev/null
GL_LIB="$PWD/src/FeatherRender.Native/bin/Release/net10.0/$RID/publish/$LIB"

# ---- 1) 生成并编译桥
echo "== 生成 JNI 桥（GLBridge.java + fr_bridge_jni.c）"
python3 "$HIJACK/gen_hijack_bridge.py" --xml "$XML" --out "$GEN"
echo "== 编译 agent 与 JNI 桥"
"$JAVAC" -d "$BUILD/agent-classes" \
  "$HIJACK/agent/featherrender/hijack/Agent.java" \
  "$HIJACK/agent/featherrender/hijack/HijackTransformer.java" \
  "$HIJACK/agent/featherrender/hijack/ClassRewriter.java" \
  "$GEN/featherrender/hijack/GLBridge.java"
printf 'Premain-Class: featherrender.hijack.Agent\n' > "$BUILD/MANIFEST.MF"
"$JAR" --create --file "$BUILD/fr-hijack-agent.jar" --manifest "$BUILD/MANIFEST.MF" -C "$BUILD/agent-classes" .
if [ "$(uname -s)" = "Darwin" ]; then
  clang -O2 -fPIC -dynamiclib -I"$JNI_INC" -I"$JNI_INC/$JNI_SUB" "$GEN/fr_bridge_jni.c" -o "$BUILD/libfrhijack.dylib"
else
  clang -O2 -fPIC -shared -I"$JNI_INC" -I"$JNI_INC/$JNI_SUB" "$GEN/fr_bridge_jni.c" -o "$BUILD/libfrhijack.so"
fi

# ---- 2) 编译 Victim 与 LWJGL 替身（注意：没有任何 FeatherRender 渲染 API，也没有真实 LWJGL）
echo "== 编译 Victim（源码里只有 org.lwjgl.opengl.GL*C 调用）"
"$JAVAC" -d "$BUILD/victim-classes" \
  $(find "$HIJACK/demo" -name '*.java') \
  "$GEN/featherrender/hijack/GLBridge.java"

# ---- 3) 不挂 agent：替身类的 native 方法没有实现 → 预期失败
echo
echo "== 对照：不挂 agent 直接运行 Victim"
set +e
NO_AGENT_OUT="$(FR_LIB="$GL_LIB" "$JAVA" -Djava.library.path="$BUILD" -cp "$BUILD/victim-classes" Victim 2>&1)"
NO_AGENT_RC=$?
set -e
if [ $NO_AGENT_RC -ne 0 ] && echo "$NO_AGENT_OUT" | grep -q "UnsatisfiedLinkError"; then
  echo "[通过] 未挂 agent 时 Victim 失败（$(echo "$NO_AGENT_OUT" | grep -m1 UnsatisfiedLinkError | sed 's/^[[:space:]]*//' | cut -c1-110)）"
else
  echo "[失败] 未挂 agent 的对照没有按预期失败（rc=$NO_AGENT_RC）"
  echo "$NO_AGENT_OUT" | tail -5
fi

# ---- 4) 挂 agent：运行时改字节码，全部 GL 调用改道 FeatherRender
echo
echo "== 挂上 -javaagent 运行 Victim"
echo "（stderr 为 agent 的改写日志）"
FR_LIB="$GL_LIB" "$JAVA" -Djava.library.path="$BUILD" \
  -javaagent:"$BUILD/fr-hijack-agent.jar" \
  -cp "$BUILD/victim-classes" \
  Victim
