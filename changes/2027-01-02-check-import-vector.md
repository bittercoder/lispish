---
bump: patch
type: fixed
---
`lispish check` now warns of an `import` that would not run, such as `(import [System.Array :as Arrays])`, and offers the form without the square brackets.
