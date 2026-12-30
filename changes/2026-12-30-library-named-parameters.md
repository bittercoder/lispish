---
bump: minor
type: changed
---
Library functions that take options, such as `supervisor`, `f/bar` and `flow/graph`, now declare them by name, so editors
list them with their defaults and complete them. `forward`, `flow/graph` and the flow pictures now report a misspelled
option, which they ignored before. The other functions word an unknown option as "unknown keyword".
