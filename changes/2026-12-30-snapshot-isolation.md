---
bump: patch
type: added
---
`(dosync :isolation :snapshot ...)` checks only the trefs a transaction changes, so one that reads many of them isn't run
again when others change them.
