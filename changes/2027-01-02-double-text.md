---
bump: minor
type: changed
---
`println`, `print` and `str` show a `Double` with its decimal point, as it's shown inside a collection. `(str 6.0)` is
`"6.0"`, not `"6"`. Infinity and "not a number" are `##Inf`, `##-Inf` and `##NaN`. For the .NET text, use `(.ToString x)`
or `format`.
