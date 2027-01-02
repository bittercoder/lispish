---
bump: minor
type: changed
---
Strict mode now reports two mistakes that it missed. Reading a key that a written map doesn't have, as in
`(:port {:host "localhost"})`, gives `nil`. A copy of a declared `(or ...)`, such as `(let [shown id] ...)`, is
reported where `id` would be.
