#!/bin/bash
# Builds static libssh2 and OpenSSL for one architecture into macOS/.dependencies.
#   Scripts/build-libssh2.sh arm64|x86_64
# libssh2 1.11.1 is the newest release, but published vulnerabilities (for example
# CVE-2026-55200 and CVE-2026-66032) are fixed only after it. A reviewed upstream commit is
# pinned instead. Check https://github.com/libssh2/libssh2 before every Sutty release.
set -euo pipefail
cd "$(dirname "$0")/.."

libssh2_commit=8e93749dc25ebf3db627500078f1c735ac991b56
openssl_version=3.5.10
openssl_sha256=809c73022dfbda5dc7c6c6908cb838d59cbbace61c02f4e6b5cbf0b3c456ca03
export MACOSX_DEPLOYMENT_TARGET=14.0

architecture="${1:-}"
case "$architecture" in
  arm64) target=darwin64-arm64-cc ;;
  x86_64) target=darwin64-x86_64-cc ;;
  *) echo "Usage: $0 arm64|x86_64" >&2; exit 2 ;;
esac

prefix="$PWD/.dependencies/$architecture"
stamp="$prefix/version"
version="$libssh2_commit $openssl_version"
if [ -f "$stamp" ] && [ "$(cat "$stamp")" = "$version" ]; then
  echo "libssh2 is already built."
  exit 0
fi
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
jobs="$(sysctl -n hw.ncpu)"

curl -fsSL -o "$work/openssl.tar.gz" \
  "https://github.com/openssl/openssl/releases/download/openssl-$openssl_version/openssl-$openssl_version.tar.gz"
echo "$openssl_sha256  $work/openssl.tar.gz" | shasum -a 256 -c -
tar -xzf "$work/openssl.tar.gz" -C "$work"
(
  cd "$work/openssl-$openssl_version"
  ./Configure "$target" --prefix="$prefix" --libdir=lib --openssldir=/etc/ssl \
    no-shared no-module no-tests no-apps no-docs no-legacy no-quic > /dev/null
  make -s -j "$jobs" build_sw > /dev/null
  make -s install_dev > /dev/null
)

git init -q "$work/libssh2"
git -C "$work/libssh2" fetch -q --depth 1 https://github.com/libssh2/libssh2 "$libssh2_commit"
git -C "$work/libssh2" checkout -q FETCH_HEAD
[ "$(git -C "$work/libssh2" rev-parse HEAD)" = "$libssh2_commit" ]
cmake -S "$work/libssh2" -B "$work/build" -DCMAKE_BUILD_TYPE=Release \
  -DCMAKE_OSX_ARCHITECTURES="$architecture" -DCMAKE_INSTALL_PREFIX="$prefix" -DCMAKE_INSTALL_LIBDIR=lib \
  -DCMAKE_C_FLAGS="-I$prefix/include" -DCRYPTO_BACKEND=OpenSSL -DOPENSSL_ROOT_DIR="$prefix" -DOPENSSL_USE_STATIC_LIBS=ON \
  -DOPENSSL_INCLUDE_DIR="$prefix/include" -DOPENSSL_CRYPTO_LIBRARY="$prefix/lib/libcrypto.a" \
  -DOPENSSL_SSL_LIBRARY="$prefix/lib/libssl.a" -DCMAKE_IGNORE_PREFIX_PATH="/usr/local;/opt/homebrew" \
  -DLIBSSH2_USE_PKGCONFIG=OFF -DPICKY_COMPILER=OFF \
  -DBUILD_SHARED_LIBS=OFF -DBUILD_EXAMPLES=OFF -DBUILD_TESTING=OFF -DENABLE_ZLIB_COMPRESSION=OFF > /dev/null
cmake --build "$work/build" --target install -j "$jobs" > "$work/build.log" 2>&1 || { cat "$work/build.log"; exit 1; }
# Headers and library must come from the same OpenSSL. Homebrew often has another version.
if grep -rhoE "(/usr/local/include/openssl|/opt/homebrew)[^ ]*" "$work/build" --include="*.d" | sort -u | grep .; then
  echo "libssh2 was built with another OpenSSL." >&2
  exit 1
fi
echo "$version" > "$stamp"
ls -l "$prefix/lib/"*.a
