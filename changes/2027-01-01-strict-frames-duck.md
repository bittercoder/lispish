---
bump: patch
type: fixed
---
The functions of `lispish.frames` and `lispish.duck` declare what they return, which is checked as they run, and strict
mode reports nothing in `lispish.duck`.
