---
bump: patch
type: fixed
---
When `flow/inline` meets an edge that reads a port a subflow doesn't have, the error now lists the subflow's ports.
