---
bump: minor
type: changed
---
Type arguments of a generic union are now checked all the way down when a program runs: a parameter of type
`(Tree Int32)` refuses a tree that holds a string anywhere in it, and says where. Each value is looked through once.
