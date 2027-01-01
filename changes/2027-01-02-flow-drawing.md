---
bump: patch
type: fixed
---
`flow/->svg` no longer fails on a graph with an edge from a node that isn't in it, and `flow/->ascii` no longer fails on a
node whose `:label` is a keyword. None of the flow drawing functions draws an edge to or from a missing node.
