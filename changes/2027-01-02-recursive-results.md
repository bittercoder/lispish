---
bump: minor
type: changed
---
Lispish now works out what recursive functions return, including functions that call each other and `defn-async`
functions that await themselves. It also works out the type of `using`, `fstr`, `fn` and of reading a key from a typed
`Map`. Strict mode asks for `:returns` less often, and can report a wrong type that it missed before. When it says that a
type is unknown, it now says why.
