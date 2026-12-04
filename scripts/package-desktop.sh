#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
platform=${1:?pass linux-x64, macos-arm64, or windows-x64}
case "$platform" in
    linux-x64) installer=install-linux.sh; binary=code-flow ;;
    macos-arm64) installer=install-macos.sh; binary=code-flow ;;
    windows-x64) installer=install-windows.ps1; binary=code-flow.exe ;;
    *) echo "Unsupported platform: $platform" >&2; exit 2 ;;
esac
target=${CARGO_TARGET_DIR:-"$PWD/target"}
cargo build --locked --release --bin code-flow
stage=$(mktemp -d)
trap 'rm -rf -- "$stage"' EXIT
mkdir -p "$stage/payload" "$PWD/dist"
install -m 755 "$target/release/$binary" "$stage/payload/$binary"
install -m 755 "$installer" "$stage/$installer"
install -m 644 code-flow.svg "$stage/code-flow.svg"
install -m 644 docs/desktop-packages.md "$stage/INSTALL.md"
archive="$PWD/dist/code-flow-$platform"
if [[ "$platform" == windows-x64 ]]; then
    # bsdtar creates a ZIP the Windows Explorer can extract.
    "$(cygpath -u "$SYSTEMROOT")/System32/tar.exe" -a -cf "$archive.zip" -C "$stage" .
else
    tar -czf "$archive.tar.gz" -C "$stage" .
fi
