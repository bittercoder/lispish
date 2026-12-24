#!/usr/bin/env bash
# Runs a release as someone who had it would, and fails unless each command says it is that version.
#   scripts/smoke-release.sh VERSION tools FOLDER    the tools installed in FOLDER with --tool-path
#   scripts/smoke-release.sh VERSION images PREFIX   the images PREFIX/lispish and PREFIX/lispish-web
set -euo pipefail

version=$1
work=$(mktemp -d)
trap 'rm -f "$work/version.lsp"; rmdir "$work"' EXIT
echo '(System.Console:WriteLine (lispish-version))' > "$work/version.lsp"
# The web image runs as a user other than the one who made these.
chmod 755 "$work"
chmod 644 "$work/version.lsp"

case $2 in
    tools)
        folder=$(cd "$3" && pwd)
        lispish() { "$folder/lispish" "$@"; }
        web() { "$folder/lispish-web" "$@"; }
        ;;
    images)
        prefix=$3
        lispish() { docker run --rm -v "$work:/app:ro" "$prefix/lispish" "$@"; }
        web() { docker run --rm -v "$work:/app:ro" "$prefix/lispish-web" "$@"; }
        ;;
    *)
        echo "smoke: the second argument is tools or images, not $2" >&2
        exit 2
        ;;
esac

expect() {
    local wanted=$1 got
    shift
    got=$("$@")
    if [ "$got" != "$wanted" ]; then
        echo "smoke: $* printed '$got', not '$wanted'" >&2
        exit 1
    fi
    echo "ok: $*"
}

cd "$work"
expect "lispish $version" lispish --version
expect "$version" lispish version.lsp
expect "$version" web version.lsp
