---
bump: patch
type: fixed
---
`lispish check` now warns of a capitalised name that nothing defines, such as `(println Total)`. It also reports `(typeof Box)` where a plain `require` of a module does not bring in `Box`.
