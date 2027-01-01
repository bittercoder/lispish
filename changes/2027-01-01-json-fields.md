---
bump: minor
type: fixed
---
`System.Text.Json` can now read back record fields that have no type, a typed collection such as `(List Integer)`, or a
union, and a record's name can be a type argument, as in `Deserialize<car>`. A large integer in a record is written as a
number. A case of a union inside a field, list or map is now written with a `$type` property that names it.
