---
bump: patch
type: added
---
`check` knows the channels that `ch/split` gives. Where `:ports` is written out, `(get ports :even)` is a channel, with
no `expect` around it.
