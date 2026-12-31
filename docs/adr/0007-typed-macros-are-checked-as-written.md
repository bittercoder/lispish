# Typed macros are checked as they are written

A macro whose shape types its parts has each call checked against the shape, without expanding it. Findings then point
at code that the user wrote.

We rejected checking the expansion of such a macro, where an error would be in code the user never saw.

A macro with no typed shape and one template is still checked by expanding it, and only findings inside what the user wrote
are reported.
