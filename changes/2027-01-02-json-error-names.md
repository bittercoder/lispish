---
bump: patch
type: fixed
---
Errors from reading JSON name types as your program does, such as `Integer` or the name of a union, and no longer show
`LispishDefined`. A `BigInteger` field given the wrong value says what it was given, not that an item in it is wrong.
