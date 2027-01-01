---
bump: patch
type: fixed
---
`check` now checks what a generic union with one case holds, when the case has the union's name. It also
accepts a generic union whose name starts with a lowercase letter, as in `(cell Integer)`.
