---
bump: patch
type: changed
---
The editor answers sooner in large files. A completion sent with an edit is no longer kept waiting for the file to be
checked again, working out one type reads only the definitions that it needs, and `lispish check` is quicker on a file
with many definitions.
