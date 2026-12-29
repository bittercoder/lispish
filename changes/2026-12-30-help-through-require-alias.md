---
bump: patch
type: fixed
---
In the browser's editor and the REPL, a name from a module that ships with Lispish, such as `f/bar` after
`(require lispish.frames :as f)`, is now completed and shows how it is written before the `require` has been run.
