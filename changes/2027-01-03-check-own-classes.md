---
bump: patch
type: fixed
---
`lispish check` and your editor know more about your own classes. They report an object that `def` or `let` names and
that can't be of the class a function takes. A `match` on `:exact` and `:derived` of one class now covers the class, and
they no longer report values or matches that they can't judge.
