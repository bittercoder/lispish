---
bump: patch
type: fixed
---
`check` and the editor now know that a literal such as `2.0f` is a `Single`.
Before, they said its type was unknown until it runs.
