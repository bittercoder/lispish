---
bump: patch
type: fixed
---
A `set!` of one name no longer stops `lispish check` judging other names with the same spelling. A name that `set!` changes is now checked against its declared type.
