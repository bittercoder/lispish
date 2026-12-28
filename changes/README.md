# Changes not yet released

A change that someone using Lispish would notice adds a file here, named for the day it was written and what changed,
such as `2026-12-29-flatten-vectors.md`:

```markdown
---
bump: patch
type: fixed
---
`flatten` now looks inside vectors, as it does in Clojure.
```

| Line | Values |
|---|---|
| `bump` | `patch` for features and fixes. `minor` if a working program could stop working. `major` only when asked |
| `type` | `added`, `changed` or `fixed` |

The text is the entry in `CHANGELOG.md` and on the releases page. Releasing removes the files.
[The releasing skill](../.claude/skills/releasing/SKILL.md) has the rest.
