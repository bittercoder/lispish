#!/usr/bin/env bash
# Runs a release as someone who had it would, and fails unless each command says it is that version, a project that
# uses a package from nuget.org runs after lispish restore with no .NET SDK, and the language server answers.
#   scripts/smoke-release.sh VERSION tools FOLDER    the tools installed in FOLDER with --tool-path
#   scripts/smoke-release.sh VERSION images PREFIX   the images PREFIX/lispish and PREFIX/lispish-web
set -euo pipefail

version=$1
work=$(mktemp -d)
trap 'rm -r "$work"' EXIT
echo '(System.Console:WriteLine (lispish-version))' > "$work/version.lsp"
# The web image runs as a user other than the one who made these.
chmod 755 "$work"
chmod 644 "$work/version.lsp"

# A package with native libraries, one for each processor.
app=$work/app
mkdir "$app"
cat > "$app/project.lsp" <<EOF
(project answer
  (:lispish "$version")
  (:packages ("Microsoft.Data.Sqlite" "10.0.0"))
  (:main "app.lsp"))
EOF
cat > "$app/app.lsp" <<'EOF'
(define connection (new Microsoft.Data.Sqlite.SqliteConnection "Data Source=:memory:"))
(.Open connection)
(define query (.CreateCommand connection))
(set! (.CommandText query) "select 6 * 7")
(System.Console:WriteLine (.ExecuteScalar query))
EOF

case $2 in
    tools)
        folder=$(cd "$3" && pwd)
        lispish() { "$folder/lispish" "$@"; }
        web() { "$folder/lispish-web" "$@"; }
        # There is an SDK here, so lispish-web is told of a dotnet that is not there.
        restored() {
            lispish restore "$app" >&2 &&
                DOTNET_HOST_PATH="$work/no-dotnet" web "$app"
        }
        ;;
    images)
        prefix=$3
        lispish() { docker run --rm -i -v "$work:/app:ro" "$prefix/lispish" "$@"; }
        web() { docker run --rm -v "$work:/app:ro" "$prefix/lispish-web" "$@"; }
        # As site/installing.md has it: restored in the image with the SDK, and run in the one without.
        restored() {
            cat > "$work/Dockerfile" <<EOF
FROM $prefix/lispish AS build
COPY project.lsp lispish.lock.jso[n] ./
RUN lispish restore
COPY . .

FROM $prefix/lispish-web
COPY --from=build /app .
EOF
            # The builder that Docker itself has, named for the context, which can use the images that were just loaded.
            docker buildx build --builder "$(docker context show)" --load -t smoke/restored -f "$work/Dockerfile" "$app" >&2 &&
                docker run --rm smoke/restored &&
                docker rmi smoke/restored >&2
        }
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

# The language server, given what an editor first says to it and then told to stop.
message() { printf 'Content-Length: %d\r\n\r\n%s' "${#1}" "$1"; }
editor() {
    {
        message '{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}'
        message '{"jsonrpc":"2.0","id":2,"method":"shutdown"}'
        message '{"jsonrpc":"2.0","method":"exit"}'
    } | lispish lsp | grep -ao '"serverInfo":{[^}]*}'
}

cd "$work"
expect "lispish $version" lispish --version
expect "$version" lispish version.lsp
expect "$version" web version.lsp
expect 42 restored
expect "\"serverInfo\":{\"name\":\"lispish\",\"version\":\"$version\"}" editor
