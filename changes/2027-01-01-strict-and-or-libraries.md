---
bump: patch
type: fixed
---
Strict mode now knows that `and` and `or` of Booleans give a Boolean, that a value `hash-map?` holds of is a map, and
that one `chan?` or `pid?` holds of is a channel or a process. The channel, process, display, ordering and formatting
libraries report no unknown types in strict mode.
