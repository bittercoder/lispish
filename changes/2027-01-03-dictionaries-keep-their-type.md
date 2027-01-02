---
bump: minor
type: changed
---
A mutable dictionary keeps the key and value types that it is first declared with, such as
`(MutableDictionary String Integer)`, and checks every later write. Before, code that took it as a plain
`MutableDictionary` could put anything in it. Such a dictionary can no longer be passed as a
`(MutableDictionary String Number)`. A dictionary made by `new` or by .NET has to be declared with the types that .NET
gave it.
