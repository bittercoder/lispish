---
bump: patch
type: fixed
---
`lispish check` reports `:accepts T` where there is no conversion from `T`. It also no longer uses a conversion between
one module's types for another module's types of the same names.
