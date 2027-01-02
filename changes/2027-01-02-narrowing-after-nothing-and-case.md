---
bump: minor
type: changed
---
A name is narrowed after a call to a function declared `:returns Nothing`, after a `cond` clause that throws, and in
the results of `case`. A test such as `(matches? (LazySeq Integer) s)` no longer says what the items of `s` are, as it
doesn't look at them.
