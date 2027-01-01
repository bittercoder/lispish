---
bump: patch
type: changed
---
Types are now worked out for `loop` names, names taken apart by a pattern, rest parameters, `nth`, `deref` of an atom,
`apply` and what static .NET methods return, so strict mode asks for fewer `expect`s and `check` finds more mistakes.
Strict mode now says that a union such as `shape` may not be the case that is wanted, in place of calling it unknown.
