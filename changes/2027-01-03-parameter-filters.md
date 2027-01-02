---
bump: patch
type: added
---
`:strict true`, `:filter` and `:rejects` on a parameter or record field say which arguments it takes. A filter can be a
pure function. `(w :type Double :strict true)`
refuses an Integer instead of converting it.
