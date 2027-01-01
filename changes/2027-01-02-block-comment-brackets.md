---
bump: patch
type: fixed
---
Typing a `#| |#` block comment inside a form in the REPL or the Playground no longer adds a closing bracket for each key.
The brackets that were already waiting stay after the cursor, and end up after the comment when you close it.
