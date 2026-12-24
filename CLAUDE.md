# Lispish

- **Errors.** Before adding or changing anything that can fail or report a problem, use the `writing-errors` skill
  (`.claude/skills/writing-errors`). A new or reworded error needs a case in
  `tests/Lispish.Tests/ErrorCases`, recorded with `scripts/record-errors.sh`; read its output before calling the work
  done.
- **Docs.** Before changing `site/` or the README, use the `writing-docs` skill.
