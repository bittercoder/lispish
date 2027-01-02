---
bump: patch
type: fixed
---
In the editor, renaming a name that a shared loaded file uses is now refused when another program defines that name too.
Before, the rename changed the shared file and broke the other program.
