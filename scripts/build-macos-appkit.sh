#!/usr/bin/env bash
set -euo pipefail

output=${1:?pass the AppKit executable destination}
architecture=${2:-$(uname -m)}
case "$architecture" in
    arm64|x86_64) ;;
    *) echo "Unsupported macOS architecture: $architecture" >&2; exit 2 ;;
esac
root=$(cd "$(dirname "$0")/.." && pwd)
build=$(mktemp -d)
trap 'rm -rf -- "$build"' EXIT
node "$root/desktop/macos/embed-review.mjs" "$build/review-page.swift"
swiftc -O -target "$architecture-apple-macos13.0" "$root"/desktop/macos/*.swift "$build/review-page.swift" -o "$output"
codesign --force --sign - "$output"
