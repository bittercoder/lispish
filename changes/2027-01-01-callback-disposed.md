---
bump: patch
type: fixed
---
A host that disposes an evaluator while one of its callbacks is running on a .NET thread no longer has the process
ended by an `ObjectDisposedException`. A callback that returns nothing stops quietly.
