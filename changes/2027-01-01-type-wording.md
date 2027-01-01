---
bump: patch
type: fixed
---
Clearer type errors: a lazy sequence is called one and `(Seq T)` is suggested, records of one name from two modules are
written with their modules, a wrong result is no longer called a parameter named `returns`, and `extend` says how it
writes a type such as `String`. The second argument of `reduce` is now named `coll` in signatures.
