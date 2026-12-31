---
bump: patch
type: fixed
---
Checking a very deeply nested value of a generic union no longer overflows the stack where it is nested through a shape,
`and` or `or`. A type parameter written inside a shape in a `defunion` field is no longer an unknown type.
