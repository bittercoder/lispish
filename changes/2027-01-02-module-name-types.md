---
bump: patch
type: added
---
A type that a module exports can be written with the module's own name, such as `acme.geo/Point`, once the file has
required the module. So can the test of such a record or union. This works with or without `:as` and `:refer`.
