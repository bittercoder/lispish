---
bump: minor
type: changed
---
Records and union cases are .NET classes, like C# records, so they can be passed to .NET, serialized and used as types
in `defclass`. Read a field with `(:title book)` or `(.Title book)`: the `book-title` readers are gone. `defrecord`
takes typed fields, `:struct` and `:members`, and `with` makes a changed copy.
