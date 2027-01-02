---
bump: patch
type: fixed
---
When JSON names a case that a union doesn't have, the hint now lists the union's cases even if another evaluator in
the same process, such as an editor's, has a union with the same name.
