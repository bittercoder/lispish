---
bump: patch
type: fixed
---
`lispish check` and your editor report `->Cup`, `map->Cup` and `(new Cup ...)` for a record `Cup`, which fail when the
program runs. A record's constructor is its name, as in `(Cup 1)`.
