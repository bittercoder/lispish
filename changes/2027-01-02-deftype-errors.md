---
bump: patch
type: changed
---
When a value does not fit a type that `deftype` named, the error now shows what the name stands for, as in
`Small, which is (Integer :min 1 :max 10)`.
