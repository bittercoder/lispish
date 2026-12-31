---
bump: minor
type: fixed
---
A `match` on a parameter declared as one case of a union, such as `(u :type a)`, needs only that case. For a union whose
cases say which type they make with `:as`, running now asks for the cases of the declared type, as `lispish check` does.
On a .NET union, a protocol pattern covers the cases that have its methods.
