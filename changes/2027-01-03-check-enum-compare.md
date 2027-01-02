---
bump: patch
type: fixed
---
`check` and the editor no longer report a comparison of a .NET enum value with the keyword for one of its members, such as `(= (new System.DayOfWeek) :Sunday)`.
A keyword that names no member is reported, as it is when the program runs.
