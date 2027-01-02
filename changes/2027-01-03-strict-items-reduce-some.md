---
bump: minor
type: changed
---
Strict mode reports items of unknown type that `reduce`, `some`, `every?`, `any?`, `take-while`, `sort-by` or your own
generic function gives a typed function, as it did for `map`. It also reports an unknown argument to a parameter that
has a function type, and `sort-by` reports a key function that can't take the items.
