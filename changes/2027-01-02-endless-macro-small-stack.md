---
bump: patch
type: fixed
---
On a host with a small stack, a macro that expands without end is now always reported as that. It could be reported as
"The code is nested too deeply".
