---
bump: patch
type: fixed
---
`lispish check` and your editor report a function given to `swap!`, `commute!`, `send` or `send-off` that takes another
number of arguments than it is called with. `(swap! total add)`, where `add` takes two, fails when the program runs.
