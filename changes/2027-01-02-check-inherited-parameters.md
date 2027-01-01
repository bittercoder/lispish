---
bump: patch
type: fixed
---
`lispish check` and the editor now report a method whose parameter type differs from the one that its interface or base
class gives it. A wrong argument to a built-in such as `+` no longer advises you to change a declared type. For a wrong
value at a key of a record's field, the run now underlines the value.
