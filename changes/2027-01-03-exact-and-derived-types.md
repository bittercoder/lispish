---
bump: patch
type: added
---
`(Animal :exact)` takes an `Animal` but nothing derived from it, and `(Animal :derived)` takes only what derives from
`Animal`. The checker also knows that `(new Animal)` is exactly an `Animal`, so it reports one given where a derived
class is wanted.
