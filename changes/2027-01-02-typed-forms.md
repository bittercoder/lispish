---
bump: minor
type: changed
---
The checker now knows what `lazy-seq`, `receive` and `doto` give, so a result from one of them is checked against the
type declared for it.
