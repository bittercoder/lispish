# Tools

This section is for when your code moves out of the browser or a single file. It covers how to organise a project, edit
code comfortably, find out why something went wrong and help a coding agent write it. A project is a folder with a `project.lsp` in it, and two
commands check it:

```sh
lispish check
lispish test
```

`check` reports mistakes without running the program, and `test` runs its tests.

On day one, [set up your editor](editor-setup.md). When you have a program to keep, read about
[projects](projects.md) and [testing](testing.md). The rest can wait until you need it.

## Projects

A project records which version of Lispish and which packages your program needs. Start with
[projects](projects.md). [Testing and checking](testing.md) shows how to write tests,
[publishing](publishing.md) makes a folder that runs on a machine without the .NET SDK, and [upgrading](upgrading.md) moves a project to a
newer version.

To share code between projects, [use a library from a package](libraries.md) or
[make your own](making-libraries.md).

## Editors and formatting

[Editor setup](editor-setup.md) connects your editor to the language server. It gives you
[features](editor-features.md) such as completion, and [warnings](editor-warnings.md) before you run anything.

The [formatter](formatter.md) tidies code, and [Parinfer](parinfer.md) keeps brackets in step with indentation. The
REPL has its own [editing help](repl-editing.md). If you're building a tool of your own, see
[requests for tools](tool-protocol.md).

## Debugging

The [debugger](debugging.md) lets you stop a program and look at its values as you step through it. There's more for
[processes and async code](debugging-processes.md), [the standard library](debugging-library.md) and
[flows](debugging-flows.md). You can also [watch a flow live](live-flows.md) in VS Code.

## Coding agents

If an agent writes your Lispish, give it [the primer](agents.md), which also lists
[common mistakes](agent-mistakes.md). It can look names up with `lispish doc`. The site has each page as Markdown, and
an index of them at [llms.txt](https://lispish.bittercoder.net/llms.txt).

## In the browser

You can try Lispish without installing it. [Try It!](playground.md) runs your code in the browser and steps through it.
Some things don't work there, and [browser limitations](browser.md) lists them.
