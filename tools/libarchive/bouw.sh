#!/bin/bash
# Bouwt libarchive (wasm) met de JavaScript-laag van libarchive.js, uit vastgelegde bronnen. Draait in de container emscripten/emsdk.
# Uitkomst in ./uit: libarchive.js, worker-bundle.js, libarchive.wasm. Die horen in TransparentBrowser/editor/archief.
set -euo pipefail
export SOURCE_DATE_EPOCH=0
hier=$PWD; werk=$(mktemp -d); voor=$werk/klaar; mkdir -p "$voor" uit
bron() { # naam repo commit
  git init -q "$werk/$1"; git -C "$werk/$1" fetch -q --depth 1 "$2" "$3"; git -C "$werk/$1" checkout -q FETCH_HEAD
  [ "$(git -C "$werk/$1" rev-parse HEAD)" = "$3" ]; }
bron zlib https://github.com/madler/zlib.git 99623ef7097352da7993ba614161fd6a311e046e                   # 1.4
bron bzip2 https://github.com/libarchive/bzip2.git 6a8690fc8d26c815e798c588f796eabe9d684cf0            # 1.0.8
bron xz https://github.com/tukaani-project/xz.git 4ff438ec456af147cd881dc2e168c7d555ef5b51             # 5.8.5
bron mbedtls https://github.com/Mbed-TLS/mbedtls.git 82e69999f91126589a28b70dd75b69fbcabe2711          # 3.6.8
bron libarchive https://github.com/libarchive/libarchive.git 27cbc7827172698143e440801fc0ba39ccb4f1f5  # 3.8.9
bron js https://github.com/nika-begiashvili/libarchivejs.git 0989c1a6db20d030d793b1763e20d880068091bd  # 2.0.2
git -C "$werk/mbedtls" submodule update -q --init --depth 1

export CFLAGS="-O3 -ffile-prefix-map=$werk=."
bouw() { local map=$1; shift; emcmake cmake -S "$werk/$map" -B "$werk/$map/uit" -DCMAKE_BUILD_TYPE=Release -DCMAKE_INSTALL_PREFIX="$voor" -DCMAKE_FIND_ROOT_PATH="$voor" -DBUILD_SHARED_LIBS=OFF "$@" > "$werk/$map.log" 2>&1 \
  && cmake --build "$werk/$map/uit" -j "$(nproc)" >> "$werk/$map.log" 2>&1 && cmake --install "$werk/$map/uit" >> "$werk/$map.log" 2>&1 || { tail -60 "$werk/$map.log"; exit 1; }; }
bouw zlib -DZLIB_BUILD_TESTING=OFF -DZLIB_BUILD_SHARED=OFF
(cd "$werk/bzip2" && for f in blocksort huffman crctable randtable compress decompress bzlib; do emcc $CFLAGS -D_FILE_OFFSET_BITS=64 -c $f.c -o $f.o; done && emar rcs "$voor/lib/libbz2.a" ./*.o && cp bzlib.h "$voor/include/")
bouw xz -DXZ_THREADS=no -DXZ_NLS=OFF -DXZ_DOC=OFF -DXZ_TOOL_XZ=OFF -DXZ_TOOL_XZDEC=OFF -DXZ_TOOL_LZMADEC=OFF -DXZ_TOOL_LZMAINFO=OFF -DXZ_TOOL_SCRIPTS=OFF -DBUILD_TESTING=OFF
bouw mbedtls -DENABLE_PROGRAMS=OFF -DENABLE_TESTING=OFF -DMBEDTLS_FATAL_WARNINGS=OFF
bouw libarchive -DENABLE_TEST=OFF -DENABLE_TAR=OFF -DENABLE_CPIO=OFF -DENABLE_CAT=OFF -DENABLE_UNZIP=OFF -DENABLE_OPENSSL=OFF -DENABLE_MBEDTLS=ON -DENABLE_LIBXML2=OFF -DENABLE_EXPAT=OFF -DENABLE_PCREPOSIX=OFF -DENABLE_PCRE2POSIX=OFF \
  -DENABLE_LIBB2=OFF -DENABLE_LZ4=OFF -DENABLE_ZSTD=OFF -DENABLE_ACL=OFF -DENABLE_XATTR=OFF -DENABLE_ICONV=OFF -DENABLE_WERROR=OFF -DPOSIX_REGEX_LIB=NONE \
  -DZLIB_LIBRARY="$(ls "$voor"/lib/libz*.a | head -1)" -DZLIB_INCLUDE_DIR="$voor/include" -DBZIP2_LIBRARIES="$voor/lib/libbz2.a" -DBZIP2_INCLUDE_DIR="$voor/include" \
  -DLIBLZMA_LIBRARY="$voor/lib/liblzma.a" -DLIBLZMA_INCLUDE_DIR="$voor/include" -DMBEDTLS_INCLUDE_DIRS="$voor/include" -DMBEDTLS_LIBRARY="$voor/lib/libmbedtls.a" -DMBEDX509_LIBRARY="$voor/lib/libmbedx509.a" -DMBEDCRYPTO_LIBRARY="$voor/lib/libmbedcrypto.a"
grep -E "HAVE_(LIBZ|LIBBZ2|LIBLZMA|LIBMBEDCRYPTO) " "$werk/libarchive/uit/config.h" || true
for nodig in HAVE_LIBZ HAVE_LIBBZ2 HAVE_LIBLZMA HAVE_LIBMBEDCRYPTO; do grep -q "#define $nodig 1" "$werk/libarchive/uit/config.h" || { echo "$nodig ontbreekt"; exit 1; }; done

cd "$werk/js"
emcc $CFLAGS -I "$voor/include" -c lib/wrapper/main.c -o main.o
emcc -O3 main.o "$voor/lib/libarchive.a" "$voor/lib/liblzma.a" "$voor/lib/libbz2.a" "$(ls "$voor"/lib/libz*.a | head -1)" "$voor/lib/libmbedcrypto.a" -o src/webworker/wasm-gen/libarchive.js \
  -sMODULARIZE=1 -sEXPORT_ES6=1 -sEXPORT_NAME=libarchive -sALLOW_MEMORY_GROWTH=1 -sWASM_BIGINT=0 -sDYNAMIC_EXECUTION=0 -sENVIRONMENT=worker,node \
  -sEXPORTED_RUNTIME_METHODS=cwrap,HEAPU8 -sEXPORTED_FUNCTIONS=@lib/tools/lib.exports
# 'allocate' bestaat niet meer in de huidige Emscripten.
python3 - <<'P'
p='src/webworker/wasm-module.js';s=open(p).read()
a='string: (str) => this.allocate(this.intArrayFromString(str), "i8", 0),'
assert s.count(a)==1
open(p,'w').write(s.replace(a,'string: (str) => { const bytes = new TextEncoder().encode(str + "\\0"), at = this._malloc(bytes.length); this.HEAPU8.set(bytes, at); return at; },'))
P
npm ci --ignore-scripts --no-audit --no-fund > npm.log 2>&1 || { tail -30 npm.log; exit 1; }
npm run build > rollup.log 2>&1 || { tail -40 rollup.log; exit 1; }
cp dist/libarchive.js dist/worker-bundle.js dist/libarchive.wasm LICENSE "$hier/uit/"
cd "$hier/uit"; sha256sum *; grep -aoE "libarchive [0-9]+\.[0-9]+\.[0-9]+" libarchive.wasm | sort -u
