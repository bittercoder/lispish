---
bump: patch
type: fixed
---
A `:check` or `where` test that refuses a value now runs once for it, not up to three times. The error for such a value is
titled "Value not allowed", as its type is right. The errors for an unknown key say that the type does not allow it, and
arithmetic says that it expected a Number.
