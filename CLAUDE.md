# Lispish

- **Forms.** Before adding or changing a form (special form, macro, built-in or library function), use the
  `writing-forms` skill (`.claude/skills/writing-forms`): it is documented, its parameters are typed, signature help says
  how each structured part is written, it has friendly errors and is shown in a Playground example.
- **Errors.** Before adding or changing anything that can fail or report a problem, use the `writing-errors` skill
  (`.claude/skills/writing-errors`). A new or reworded error needs a case in
  `tests/Lispish.Tests/ErrorCases`, recorded with `scripts/record-errors.sh`; read its output before calling the work
  done.
- **Types.** Before changing how types are checked, inferred or compared, read `docs/types/spec.md`, which says what has
  to be true. A change that closes, finds or decides a gap updates it in the same pull request.
- **Comments.** Before writing or changing code, use the `writing-comments` skill. Most code should have no comments;
  public API always has XML docs.
- **Releases.** A change that a user would notice adds a note in `changes/`. Never edit a version number or
  `CHANGELOG.md`, or push a tag, outside a release. The `releasing` skill (`.claude/skills/releasing`) has the rest.
- **Editor popups.** Call the parts of the browser editor's signature panel and completion popup what
  `src/Lispish.Wasm/EDITOR-UI.md` calls them.
- **Docs.** Before changing `site/` or the README, use the `writing-docs` skill.

## Agent skills

### Issue tracker

Specs and tickets are GitHub issues in `bittercoder/lispish`, through the `gh` CLI. The repo is public. See
`docs/agents/issue-tracker.md`.

### Triage labels

The five default labels: `needs-triage`, `needs-info`, `ready-for-agent`, `ready-for-human`, `wontfix`. See
`docs/agents/triage-labels.md`.

### Domain docs

Single-context: `GLOSSARY.md` and `docs/adr/` at the repo root. See `docs/agents/domain.md`.
