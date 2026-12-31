---
bump: patch
type: fixed
---
`lispish check` and the editor now refuse a function's result that can never fit its `:returns`, a parameterised type
such as `(Vector Integer)` where another type is wanted, a record field or a `(list ...)` item of the wrong type, and a
`->` step with the wrong number of arguments. `(strict)` checks a `match` inside a record, union or class member.
`.GetType` works on lists, maps and other values of the language. A `(List A)` parameter is shown as written, an item of
a `defenum` is named by it, a union whose `(:members ...)` fail can no longer be made, and argument-rule hints and VS Code
completion accept any spelling of an enum value.
