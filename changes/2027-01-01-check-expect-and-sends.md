---
bump: patch
type: fixed
---
`lispish check` and the editor now report a type that does not exist in `expect`, `matches?`, `explain` and `fits?`,
such as `(expect Flow x)`. They also report a `commute!`, `send` or `send-off` whose result does not fit the declared
`:returns`, such as a function declared `:returns nil` that ends by sending to an agent.
