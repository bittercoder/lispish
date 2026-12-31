---
bump: minor
type: fixed
---
`System.Text.Json` can now write records, unions and classes that have a `defenum` or `defexception` type in them, which
failed with "Value cannot be null". A record in a list or a map is now written as a record on its own is, with C# property
names and numbers for enum values, so the JSON can be read back as the record's class. Such exception types are now in
the namespace of their module, or `LispishDefined`.
