---
bump: minor
type: changed
---
Passing values to .NET has fewer gaps. A keyword names an enum member (`:read-write` is `ReadWrite`), a map converts to
read-only dictionary interfaces, a type's implicit operators are used as in C#, and `case` matches members such as
`System.DayOfWeek:Monday`. `check` and editors report a keyword that a function does not take, or takes twice. A list or
set is no longer copied into a collection that .NET can write to, such as `List<T>`: make one with `new`, `cast` or
`mutable-set`.
