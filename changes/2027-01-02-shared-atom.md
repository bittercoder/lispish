---
bump: patch
type: fixed
---
`check` no longer reports a wrong type for an atom or agent in a file without a `module`, when another file loaded with it
uses the same name. That file may write a value of another type.
