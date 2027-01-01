---
bump: patch
type: fixed
---
A map keyed by a `Guid`, `DateTime` or other .NET value that JSON writes as a string now keeps its keys, and can be read
back. A field can be a .NET generic type of its own record, such as `System.Collections.Generic.List<node>` in `node`. A
record that holds a large integer in a nested record, or a union case in the browser, is written correctly in a map.
