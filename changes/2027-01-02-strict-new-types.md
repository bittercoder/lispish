---
bump: patch
type: fixed
---
`lispish check` and the editor now know that `(new System.Text.StringBuilder)` is a `System.Text.StringBuilder`, and the same for other classes, generic ones too. Passing one where another type is declared, such as a `String`, is reported, and so is a member that the class does not have.
