#!/bin/sh
# Re-records the error cases in tests/Lispish.Tests/ErrorCases, then takes what is fixed or gone off both allow lists.
# Read the diff of the .txt files before committing it.
#
#   scripts/record-errors.sh               for your own change
#   scripts/record-errors.sh --accept-new  after a merge: also lists raise sites that arrived without a case
set -e
cd "$(dirname "$0")/.."

case "$1" in
    "") mode=record ;;
    --accept-new) mode=accept ;;
    *) echo "usage: $0 [--accept-new]" >&2; exit 2 ;;
esac

if [ -x "$HOME/.dotnet11/dotnet" ]; then
    export DOTNET_ROOT="$HOME/.dotnet11" PATH="$HOME/.dotnet11:$PATH"
fi

LISPISH_ERRORS=$mode dotnet test --project tests/Lispish.ErrorCases.Tests

LISPISH_ERRORS=$mode dotnet test --project tests/Lispish.Tests --filter-class Lispish.Tests.ErrorCriteriaTests

# The errors that need DuckDB loaded have cases of their own.
LISPISH_ERRORS=$mode dotnet test --project tests/Lispish.Duck.Tests --filter-class Lispish.Tests.DuckErrorCaseTests

echo "A new or changed case can change the golden findings too: scripts/record-goldens.sh re-records them."
