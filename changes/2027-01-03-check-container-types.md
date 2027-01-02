---
bump: minor
type: changed
---
`lispish check` now reports an `(Atom Integer)` or a declared dictionary that is passed where another type is declared,
such as `(Atom Number)`. Strict mode also reports a plain `Atom`, `TRef` or `MutableDictionary` given where the type of
its contents is declared, and one value passed as two types.
