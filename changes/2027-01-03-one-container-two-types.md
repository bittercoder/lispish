---
bump: patch
type: fixed
---
`expect`, `def`, `set!` and a function's result no longer give an atom, tref or dictionary a type when they refuse the
value. One atom given as two types, as in `[a a]` for `(Tuple (Atom Integer) (Atom Number))`, is refused and stays as it
was.
