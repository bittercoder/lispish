---
bump: minor
type: changed
---
`lispish check`, strict mode and the editors now compare types in one way, by what running would accept. They report
more calls that running would refuse, such as a frame given where text is wanted, a lazy plan given to `f/from`, a
string given to `map`, or a map whose value is of the wrong type for a key. `fits?` answers the same way, so
`(fits? Decimal Number)` is now false, as a `Decimal` parameter also takes a character, so a
`Decimal` no longer counts as a `Number` for `match` coverage, type search or a constraint declared `:on Number`.
