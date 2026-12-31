---
bump: patch
type: fixed
---
A union's name is exported and referred like any other name, so `(require lispish.results :refer (Result))` lets
`Result` be written as a type, and `check` knows it too. A field of a generic union can name it applied, as in
`(Tree A)`, and unions in one file can name each other.
