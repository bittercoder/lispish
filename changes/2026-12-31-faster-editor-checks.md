---
bump: patch
type: fixed
---
The editor checks a file, completes and shows signature help with much less memory and work, above all in a file that
calls names from its `require`s, and an evaluator allocates less as it starts.
