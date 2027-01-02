---
bump: patch
type: fixed
---
A macro that expands without end inside a data frame expression, such as one in `f/with`, is now reported as that.
Before, it said the code was nested too deeply, or ran for minutes.
