# Lispish for VS Code

Editing and debugging for [Lispish](https://bittercoder.github.io/lispish/), a Lisp on .NET. The extension works on
`.lsp` files.

## Requirements

Install the [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0), then the `lispish` tool, 0.6.0 or later.
From 0.6.3, the .NET 10 SDK works too:

```sh
dotnet tool install --global lispish
```

If you have an older release, run `dotnet tool update --global lispish`.

The extension runs `lispish` from your `PATH` or from `~/.dotnet/tools`. If it's somewhere else, give its full path in
the `lispish.server.command` and `lispish.debug.command` settings.

## What you get

- [Problems as you type](https://bittercoder.github.io/lispish/editor-warnings.html), with quick fixes
- [Completion, hover, go to definition, rename and formatting](https://bittercoder.github.io/lispish/editor-features.html)
- [Debugging](https://bittercoder.github.io/lispish/debugging.html): click in the margin to set a breakpoint and press F5
- [Flow graphs and running flows](https://bittercoder.github.io/lispish/live-flows.html)
- Syntax coloring and bracket matching

The [settings](https://bittercoder.github.io/lispish/editor-setup.html#settings) are listed with the documentation.

## Problems and source

Report problems in the [issue tracker](https://github.com/bittercoder/lispish/issues). The source is in
[`editors/vscode`](https://github.com/bittercoder/lispish/tree/main/editors/vscode), under the MIT license.
