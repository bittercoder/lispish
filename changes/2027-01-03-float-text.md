---
bump: minor
type: changed
---
`println`, `print` and `str` show a `Float` with its `f`, as it's shown inside a collection. `(str (float 6))` is `"6f"`,
not `"6"`. For the .NET text, use `(.ToString x)` or `format`.
