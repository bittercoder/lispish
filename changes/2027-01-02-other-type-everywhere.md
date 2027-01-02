---
bump: minor
type: changed
---
Strict mode reports a declared `(or ...)` that may be another type in more places. Before, it reported only a declared
name or a copy of it. Now it also reports a value that a test has narrowed, a record field, a function's declared result,
an item of a written set or vector, and the result of `if`. A type test on a key, such as `(number? (:port config))`,
now narrows that key. `(get config "port")` with a string key is narrowed too.
