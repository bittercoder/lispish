---
bump: patch
type: fixed
---
Checking now knows more types. A `reify` of your own interface is reported where a number or text is wanted. A `loop`
or `reduce` that starts with `[]` or `{}` knows what is put in it. A module's record is reported where your own record
of the same name is declared.
