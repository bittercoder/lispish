---
bump: patch
type: fixed
---
When the function given to `ch/mapcat` returns something that is not a collection, the error now names `ch/mapcat` and
suggests `ch/map`.
