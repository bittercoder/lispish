---
bump: patch
type: added
---
`(Atom T)`, `(TRef T)` and `(Task T)` can be written as types, so `check` knows what `deref` and `await` give. `check`
also reports a wrong value written to an atom or tref of a known type.
