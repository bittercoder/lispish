#!/bin/sh
# Re-records tests/Lispish.LanguageServer.Tests/Goldens: what check, strict mode and the editors find in every .lsp file
# of the repository. Read the diff it leaves.
set -e
cd "$(dirname "$0")/.."
if [ -x "$HOME/.dotnet11/dotnet" ]; then
    export DOTNET_ROOT="$HOME/.dotnet11" PATH="$HOME/.dotnet11:$PATH"
fi

LISPISH_GOLDENS=record dotnet run --project tests/Lispish.LanguageServer.Tests -- -class "Lispish.LanguageServer.Tests.GoldenFindingsTests"
git diff --stat -- tests/Lispish.LanguageServer.Tests/Goldens
