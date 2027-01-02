---
bump: patch
type: changed
---
What a test says of a mutable value now ends at a call that could write to it. An example is `(get d :k)` on a mutable dictionary. Strict mode may ask for a check again after such a call.
