---
bump: patch
type: fixed
---
A macro that expands without end is reported as "Macro expansion of ... does not end". Before, it could say that the
code was nested too deeply, or that the stack was full, depending on where the stack ran out.
