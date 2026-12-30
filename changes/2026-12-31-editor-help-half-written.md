---
bump: patch
type: fixed
---
Editor help now works while code is half written. A definition that does not parse no longer removes help from the rest
of the file, and keeps its own signature. The language server now gives the same signature help as the Playground and the
REPL, including just after typing `:` and inside an empty `()`, and no longer shows option descriptions in the signature
line.
