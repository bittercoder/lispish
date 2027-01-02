---
bump: minor
type: fixed
---
A call or record that is refused because an argument does not fit no longer gives its atoms, trefs or dictionaries a
type. Atoms in a record's lazy
sequence now get theirs as they are made. A refused write names the item that is wrong. `lispish check` also asks about
containers in record fields, `def`, `set!` and inside other types, and an `Int32` dictionary passed as `Int64` is an
error.
