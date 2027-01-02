---
bump: patch
type: fixed
---
`lispish check` now warns of a bare name, such as `(area 2)`, that follows a plain `(require geo)` of a module. The program already failed on it when it ran. Go to definition and rename no longer follow such a name.
