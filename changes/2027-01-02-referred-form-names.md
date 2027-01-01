---
bump: patch
type: fixed
---
`check` and editors now warn where `(require m :refer (cond))` brings in a name that hides a built-in form. The warning
is shown at the name in the `require`.
