---
bump: patch
type: fixed
---
`meta` gives nil for an enum or union with no metadata, and `(names :meta key)` lists unions. `unknowns` no longer lists the
test that `defunion` makes. A doc string on a `defunion` is refused with a clear message. The options of `names`,
`types`, `reflect` and `meta-keys` complete.
