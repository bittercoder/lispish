---
bump: minor
type: changed
---
Strict mode now reports an item of a declared `(or ...)` collection that may be another type, such as `(first ids)`
where `ids` is a `(Vector (or String Integer))`. Before, it reported this for `nth` but not for `first`.
