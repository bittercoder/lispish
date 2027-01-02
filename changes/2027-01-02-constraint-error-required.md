---
bump: minor
type: changed
---
`defconstraint` now requires `:error`, so that every constraint says in plain words what a value has to do. Add one to
each constraint that has none, such as `:error (fn [n] "must be even")`.
