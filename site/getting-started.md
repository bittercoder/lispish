# Getting started

You can run Lispish in your browser, in a terminal REPL or from a file.

## Running examples here

Each example on this site is an editor. It runs when you first scroll to it, and again when you edit it and pause.
Code with a bracket still open waits until you close it, or press **Ctrl+]** to add the missing brackets.

A run that starts because you typed is stopped if it takes too many steps, such as in a loop you haven't finished
writing. **Ctrl+Enter** (**Cmd+Enter** on a Mac) runs the code without that limit. **Stop** appears after two seconds,
and **Reset** puts the original code back.

The first visit downloads the runtime, which is about 10 MB. Each example starts from nothing, so it can't see what
another one defined. To build something up a step at a time, use the [REPL](repl.md).

The output shows the value of each expression and anything printed. In the code, `;=>` marks an expected value, `;out>`
a printed line and `;error>` part of an error message.

```lisp
(define greeting "Hello")
;=> greeting

(System.Console:WriteLine greeting)
;out> Hello

(+ 1 2 3)
;=> 6
```

`println` prints its arguments with spaces between them. .NET's `System.Console:WriteLine` works too. Both return `nil`.

An error stops the run, so nothing after it is evaluated.

```lisp
(/ 1 0)
;error> Division by zero
```

### What the browser can't do

The browser runs the same interpreter, compiled to WebAssembly. It has no NuGet packages (`package`), new threads or
web servers, and it can't read your files. Code that needs these doesn't run here, so run it on your own machine.

[Recursion](recursion.md#recursion-that-is-too-deep) that isn't a tail call goes only a couple of hundred calls deep at
most, and less in async functions. [Browser limitations](browser.md) has the full list.

## Installing

You can [install a release](installing.md) as a .NET tool or a container image. To run Lispish from its source, you need
Git and the [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0).

It also builds for .NET 10 if you add `-p:LispishFramework=net10.0` to each `dotnet` command. That build can't define a
[union of .NET types](unions.md).

```sh
git clone https://github.com/bittercoder/lispish.git
cd lispish
dotnet run --project src/Lispish
```

That starts a REPL. In a folder with a [`project.lsp`](projects.md), add `-- repl`.

```repl
lispish> (define (square x) (* x x))
square
lispish> (square 12)
144
lispish> (exit)
```

## Using the terminal REPL

- Input that stops inside a list or string carries on to the next line.
- [Parinfer](parinfer.md) puts in closing brackets from your indentation. Set `LISPISH_PARINFER=off` to turn it off.
- **Up** and **Down** recall earlier lines.
- Suggestions appear as you type. Choose one with **Up** and **Down**, take it with **Tab** and close the list with
  **Esc**.
- A long list is shown 50 items at a time. Type `(more)` for the next page.
- After an error that offers a fix, `(fix)` shows the corrected entry and runs it. With several fixes, write
  `(fix 1)` or `(fix 2)`.
- `(clear)` clears the screen. `(exit)`, `(quit)` or **Ctrl+D** on an empty line leaves.
- Set the `NO_COLOR` environment variable to turn colour off.

## Running a file

Put code in a file, say `hello.lsp`:

```lisp no-run
(define name (if (empty? *args*) "world" (first *args*)))

(System.Console:WriteLine (System.String:Concat "Hello, " name))
```

Then give its path and any arguments. The program reads the arguments as strings in `*args*`.

```sh
dotnet run --project src/Lispish -- hello.lsp Ada
```

Running a file prints only what the code prints. The values of its expressions aren't shown. An error makes it exit
with status 1.

`dotnet run --project src/Lispish -- --help` lists what else the command takes.

`--version` prints the version of Lispish. A program can read the same string with `(lispish-version)`. A build is
version 0.2.0 unless you give it another, as in `dotnet publish src/Lispish -p:LispishVersion=0.3.0`.

[S-expressions](s-expressions.md) is where the language itself starts.
