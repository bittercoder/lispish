---
bump: patch
type: fixed
---
A conversion that a call may run through `:accepts` or `cast` counts as an effect of the function. A function that
says `(declare pure)` can no longer run an `:explicit` conversion that prints.
