---
bump: minor
type: added
---
A protocol's name is a type, which takes whatever satisfies it. A `defprotocol` signature may give types to the
parameters after the first and say `:returns`; they are checked on every call, and your editor checks `extend` methods
against the result. `check` says that a value does not satisfy a protocol in strict mode.
