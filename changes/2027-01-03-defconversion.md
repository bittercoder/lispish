---
bump: patch
type: added
---
`defconversion` converts between your own types, as in `(defconversion [(c :type Celsius)] :returns Fahrenheit ...)`.
Calls, record fields, results and `cast` use it. `:explicit` marks one that only `cast` and `:accepts` use.
`:accepts` also takes a type alone.
