---
bump: minor
type: added
---
The functions for flows, channels, processes, supervisors, display, code formatting, records and unions have types, as do
`cadr` and the other accessors. `doc`, completion and signature help show them, and `check` and the editor say when a
literal or a declared value does not fit one. The `flow/map` family of functions now shows its parameter as `args`, and
`mailbox->chan` shows `[tags] [n]`.
