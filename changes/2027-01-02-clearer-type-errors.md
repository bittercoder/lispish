---
bump: patch
type: fixed
---
A `:check` or `where` test now runs once when it refuses an argument, not up to three times. The error for such a value is
titled "Value not allowed", as its type is right. The errors for an unknown key say that the type does not allow it, and
arithmetic says that it expected a Number.
