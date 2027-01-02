---
bump: minor
type: changed
---
Lispish now works out more results that you don't declare: what `await` gives for a `defn-async` function, what a
function with type variables returns, and what functions that call each other return. Strict mode asks for `:returns`
less often, and can report a wrong type that it missed before.
