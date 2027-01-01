# Strict mode is the default

A file is strict unless `(language :types :loose)` in it, or `(:language :types :loose)` in its `project.lsp`, says
otherwise. This revises [ADR 0003](0003-strict-mode-only-changes-what-is-reported.md), in which strict mode was asked
for. Its rule stands: strict mode only changes what `lispish check` and editors report, and a program runs the same
either way.

We chose this because a value of unknown type is where a mistake waits until the program runs, and someone new doesn't
know to ask for it to be reported.

`lispish upgrade` writes the loose setting into an older project, so that an upgrade doesn't change what its build
reports. A later change to how the language behaves goes the same way: a setting in `language`, whose default is the
new behaviour, which `upgrade` writes out as the old one.
