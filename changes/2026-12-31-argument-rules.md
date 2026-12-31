---
bump: minor
type: added
---
A function can state rules between its arguments with `declare`: `only`, `require`, `limit`, `exactly-one`,
`at-most-one` and `together`. A call that breaks one fails, the editor and `check` report it before running, and
completion stops offering what a rule excludes.
