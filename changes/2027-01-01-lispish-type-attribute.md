---
bump: patch
type: added
---
The .NET classes made for records and unions carry their Lispish types in a `LispishType` attribute, so that what .NET
cannot say, such as a bound or a set of values, can be read from the class. C# code can apply the attribute too.
