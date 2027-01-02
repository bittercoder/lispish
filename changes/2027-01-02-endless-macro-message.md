---
bump: patch
type: fixed
---
A macro that expands without end is now always reported as "Macro expansion of ... does not end". Depending on where
the stack ran out, it could say that the code was nested too deeply, or that the stack was full.
