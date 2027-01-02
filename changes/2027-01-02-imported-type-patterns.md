---
bump: patch
type: fixed
---
A type pattern that uses an imported name, such as `(Uri _ :Port p)` after `(import (System Uri))`, now tells check
and the editor the types of its names, as `(System.Uri _ :Port p)` does.
