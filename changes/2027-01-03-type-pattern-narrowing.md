---
bump: patch
type: changed
---
A type pattern in `match` now narrows the value that is matched. After `(match x (String s) ...)`, strict mode knows that `x` is a `String` in that clause, and that it is not one in later clauses. A clause with `:when`, or with a pattern that looks further than the type, rules nothing out for later clauses.
