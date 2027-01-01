### Added

- You can write a type that takes `nil` as C# does, as in `Int32?` or `Nullable<Int32>`.

### Fixed

- `lispish check` reports a member of an `:implements` or `:extends` clause that gives a value its interface or base class does not allow.
- `lispish check` reports a misspelled key in a map given where an `and` type is wanted, such as `(and Map Person)`.
- When one map shape is given where another is wanted, the error names the key that differs.
