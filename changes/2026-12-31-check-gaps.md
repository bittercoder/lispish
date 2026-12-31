---
bump: patch
type: fixed
---
`check` now reports a misspelled enum keyword such as `:seagreen` for `:sea-green`, a wrong value in a step of `->` or
`->>`, and mistakes inside a local function's call that is named `check` or `infer`. `(check ...)` looks inside `when`,
`->` and `match`. A wrong enum keyword in `=` is shown at the comparison, not where the keyword was first written.
