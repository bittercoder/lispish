---
bump: patch
type: fixed
---
A record or union of another module can be a .NET type argument, as in `List<car>` after `:refer (car)`, and a generic
union can be given nested arguments, as in `Tree<List<Integer>>`. Two types of one name are told apart by their modules
wherever they appear in a type.
