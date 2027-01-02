---
bump: patch
type: added
---
A `call` clause of `defserver` can say what it replies with, as in `(call :get n :returns Integer (reply n n))`, so that
strict mode knows what `call` returns. `(Pid counter)` is the type of a process that runs the server `counter`.
