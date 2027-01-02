---
bump: minor
type: changed
---
`lispish check` now reports a .NET call that no method can take, such as `(.Substring s "x")`. In strict mode, this and an unknown or misused .NET member, such as `(.Lenght s)`, are errors. They used to be warnings or nothing.
