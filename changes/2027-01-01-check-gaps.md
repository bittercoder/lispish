---
bump: patch
type: fixed
---
`lispish check` and the editor now report more of what would fail when run:

- a `def` given a value that does not fit its type, such as a lazy sequence for a `(List Integer)`
- `(self)`, or a value declared as an agent, atom, channel, ref or process, used where another type is declared
- `cast` or `as` naming a type that does not exist
- a type in `fits?` that no value can be, such as `(and String Integer)`
