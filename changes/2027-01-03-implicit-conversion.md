---
bump: patch
type: added
---
Arguments, record fields and results are converted where C# or .NET converts implicitly. `(area 1 3)` passes `1.0` and
`3.0` to `Double` parameters, and a `DateTime` arrives as a `System.DateTimeOffset`. A whole number that a `Double` can't
hold exactly is an error.
