---
bump: patch
type: fixed
---
Strict mode no longer asks for a type in these places, because `check` now works it out:

- a value read from a map written in the program, as in `(:a m)` after `(def m {:a 1 :b "x"})`
- a property named in a type pattern, as in `(String _ :Length n)`
- the results of `wait-exit` and `spawn-monitor`
