#!/usr/bin/env bash
# Writes what an editor first says to a language server, and then tells it to stop. Pipe it into lispish lsp.
set -euo pipefail

message() { printf 'Content-Length: %d\r\n\r\n%s' "${#1}" "$1"; }
message '{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}'
message '{"jsonrpc":"2.0","id":2,"method":"shutdown"}'
message '{"jsonrpc":"2.0","method":"exit"}'
