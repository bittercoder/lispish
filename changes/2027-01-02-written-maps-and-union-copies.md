---
bump: minor
type: changed
---
`check` and your editor now report two mistakes that they missed. Reading a key that a written map doesn't have, as
in `(:port {:host "localhost"})`, gives `nil`, and loose mode reports it too where `nil` can't be used. In strict mode,
a copy of a declared `(or ...)`, such as `(let [shown id] ...)`, is reported where `id` would be.
