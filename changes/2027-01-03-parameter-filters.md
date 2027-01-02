---
bump: patch
type: added
---
`:strict true` and `:filter` on a parameter or record field say which arguments it takes. `(w :type Double :strict true)`
refuses an Integer instead of converting it.
