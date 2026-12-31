---
bump: patch
type: added
---
A case of a generic union can say which instance it makes, as in `(lit (n :type Integer) :as (Expr Integer))`. A value
of another instance is refused, and `match` doesn't ask for a case that can't be the type it is given.
