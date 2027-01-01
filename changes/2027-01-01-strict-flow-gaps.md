---
bump: patch
type: fixed
---
Strict mode now knows more types. A quoted list such as `'()` is a list, `(get m :k)` of a shape is typed as `(:k m)` is,
and a predicate of your own, such as `(defn node? [x] (and (hash-map? x) (has? x :id)))`, says of its argument what its
test says. A `match` on a quoted list is now checked for the cases it leaves out, as one on `(list ...)` is.
