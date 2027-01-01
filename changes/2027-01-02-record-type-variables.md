---
bump: patch
type: fixed
---
`defrecord` now refuses a name with type variables, such as `cell<A>`, and says to write a union with one case. Before,
the record was made under the whole name, so `(cell 1)` found nothing.
