---
bump: patch
type: fixed
---
`:returns` written inside a function's parameter list now gets one error, with a fix that moves it after the list. It no
longer also reports a wrong number of arguments at each call.
