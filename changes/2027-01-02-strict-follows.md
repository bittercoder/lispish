---
bump: patch
type: fixed
---
Strict mode knows the type of `await` on a `defn-async` function that declares `:returns`, of the names in a `receive`
pattern that names a union case, of `get` with a default, of `deref` of an agent, and of what `check`, `unknowns`,
`strict-check` and `signature` return.
