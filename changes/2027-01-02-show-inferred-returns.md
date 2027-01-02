---
bump: patch
type: fixed
---
Signature help, hover, completion and `doc` show what a function returns when it has no `:returns`. They said it was
unknown until it runs, even where `lispish check` had worked it out. Lispish also works out what a function returns when
it only calls itself as the last thing it does, so strict mode no longer asks it for `:returns`.
