---
bump: patch
type: fixed
---
More items of lazy sequences are now checked as they are used.

- A record field such as `(xs :type (LazySeq Integer))`.
- A choice such as `(or (LazySeq Integer) (LazySeq String))`. All the items have to fit the same choice.
- A sequence that was already checked for a `where` type, when the test reads another value the second time.
