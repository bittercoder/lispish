---
bump: patch
type: fixed
---
`lispish check` now reports `conj` on a .NET array, and `=` between an array and a value of another kind, such as a
vector. Both fail when the program runs.
