#!/usr/bin/env bash
# 构建 FeatherRender.Native，并把生成的 libGL.(dylib|so) 当作 OpenGL 交给纯 C 宿主测试。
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
PUB="src/FeatherRender.Native/bin/Release/net10.0/$RID/publish"
mkdir -p artifacts/mcglharness
clang -O2 tests/McGlHarness/harness.c -o artifacts/mcglharness/harness -ldl
./artifacts/mcglharness/harness "$PWD/$PUB/$LIB" artifacts/mcglharness/triangle.ppm
python3 - <<'PY'
import struct, zlib
w,h=320,240
raw=open('artifacts/mcglharness/triangle.ppm','rb').read()
i=raw.index(b'255\n')+4
rgb=raw[i:]
rows=b''.join(b'\x00'+rgb[y*w*3:(y+1)*w*3] for y in range(h))
def chunk(t,d): return struct.pack('>I',len(d))+t+d+struct.pack('>I',zlib.crc32(t+d)&0xffffffff)
open('artifacts/mcglharness/triangle.png','wb').write(b'\x89PNG\r\n\x1a\n'+chunk(b'IHDR',struct.pack('>IIBBBBB',w,h,8,2,0,0,0))+chunk(b'IDAT',zlib.compress(rows,9))+chunk(b'IEND',b''))
print('写出 artifacts/mcglharness/triangle.png')
PY
