---
bump: patch
type: changed
---
Programs that declare types now run faster. Checking a parameter, a result or an `expect` of a built-in type, a record
or a union allocates far less than it did, and a value of a union is no longer tested again by running `name?`.
