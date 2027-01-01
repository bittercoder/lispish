---
bump: minor
type: changed
---
Write `(language :types :strict)` in place of `(strict)`, and `(:language :types :strict)` in place of `(:strict)` in
`project.lsp`. The old forms are errors, with a fix in the editor, and `lispish upgrade` rewrites the one in
`project.lsp`. A file can say `(language :types :loose)` to leave strict mode in a strict project.
`language` is now the name of a form, so `lispish check` warns where a program defines that name with `def`.
