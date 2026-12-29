---
bump: patch
type: fixed
---
`(.Sum items f)`, and `.Average`, `.Min` and `.Max` with a function, no longer need the function cast to a delegate type.
They failed with "More than one method fits".
