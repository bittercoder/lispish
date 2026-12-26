# Tools

Lispish comes with commands for running a project, a formatter, a language server and a debugger. A project is a folder
with a `project.lsp` in it.

```sh
lispish check
lispish test
```

`check` reports mistakes without running the program, and `test` runs its tests.

## Projects

[Projects](projects.md) describes `project.lsp`. See [testing](testing.md), [publishing](publishing.md) and
[upgrading](upgrading.md).

## Editing

[Editor setup](editor-setup.md) connects your editor to the language server. The [formatter](formatter.md) tidies code,
and [Parinfer](parinfer.md) keeps brackets in step with indentation.

## Debugging

The [debugger](debugging.md) sets breakpoints and steps through code, including
[processes](debugging-processes.md) and [flows](debugging-flows.md).

## In the browser

The examples on this site run in your browser, with a few [limits](browser.md).
