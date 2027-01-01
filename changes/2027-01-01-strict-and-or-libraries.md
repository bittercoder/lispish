---
bump: patch
type: fixed
---
Strict mode now knows that `and` and `or` of Booleans give a Boolean, and that a value `hash-map?` holds of is a map.
The channel, process, display, ordering and formatting libraries report no unknown types in strict mode.
