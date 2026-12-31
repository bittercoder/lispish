---
bump: minor
type: added
---
Strict mode, turned on with `(strict)` in a file or `(:strict)` in `project.lsp`. `check` and the editor then report
results that can't be told, unknown values given to typed parameters and a `match` that leaves a case out.
`(strict-check my.module)` shows what it would report before you turn it on.
