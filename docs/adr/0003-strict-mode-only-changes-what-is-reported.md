# Strict mode only changes what is reported

Strict mode is now on unless a file or project turns it off: [ADR 0010](0010-strict-mode-is-the-default.md).

`(language :types :strict)` in a file, or `(:language :types :strict)` in `project.lsp`, makes `lispish check` and editors also report what they can't
tell: results and values of unknown type, and a `match` that misses a case. A program runs the same either way.

We rejected refusing to run strict code that has findings. It would give a file two meanings, and a gap in the checker
would stop a working program.
