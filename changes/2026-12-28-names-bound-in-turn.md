---
bump: patch
type: added
---
A macro's shape can say that names are bound one after another, with `(:in-turn name value)`. `for`, `doseq` and `loop`
declare theirs this way, so editors and `lispish check` follow the names they bind. See
[Names bound in turn](https://lispish.bittercoder.net/macro-shapes.html#names-bound-in-turn).
