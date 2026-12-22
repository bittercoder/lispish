# Getting started

## Running examples here

Each example on these pages is an editor, and runs by itself: when you first scroll to it, and again when you edit it
and pause for a moment, so that a mistake shows as you go. Code that is not finished, with a bracket still open, waits
until it is; **Ctrl+]** adds the brackets that it is missing. Code that is run as you type is stopped if it takes a great many steps, as a loop you have not
finished writing might, and says so.

**Ctrl+Enter** (**Cmd+Enter** on a Mac) runs it again, without that limit. **Stop** appears when a run has gone
on for two seconds, and **Reset** puts the original code back. The first visit downloads the runtime, which is about 8 MB.

Every example starts from nothing: definitions made in one are not seen by another. To build things up a step at a
time, use the [REPL](repl.md).

The output shows the value of each expression and anything that was printed. Comments in the examples say what to
expect: `;=>` gives a value, `;out>` a printed line, and `;error>` part of an error message.

```lisp
(define greeting "Hello")
;=> greeting

(System.Console:WriteLine greeting)
;out> Hello

(+ 1 2 3)
;=> 6
```

To print, use `println`, or .NET's `System.Console:WriteLine` (`System.Console.WriteLine` works too, but is less precise). Both give `nil`.

An error stops the run, so nothing after it is evaluated.

```lisp
(/ 1 0)
;error> Division by zero
```

## What the browser cannot do

The interpreter here is the same one, compiled to WebAssembly, with some limits:

- NuGet packages (`package`), new threads and web servers are not available.
- Recursion that is not a tail call can nest only about 180 calls deep, and far fewer in async functions. Calls in
  tail position have no limit.

Code that needs these is shown but does not run here. Run it on your own machine.
[Browser limitations](browser.md) has the full list.

## Installing

You need the [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0) and Git. Lispish is run from its
source. It also builds for .NET 10, with `-p:LispishFramework=net10.0` on each `dotnet` command, but without the .NET
union types:

```sh
git clone https://github.com/bittercoder/lispish.git
cd lispish
dotnet run --project src/Lispish
```

That starts a REPL:

```repl
lispish> (define (square x) (* x x))
square
lispish> (square 12)
144
lispish> (exit)
```

## Using the terminal REPL

- Input that stops inside a list or string carries on to the next line.
- **Up** and **Down** recall earlier lines.
- Suggestions are listed as you type. Choose one with **Up** and **Down** and take it with **Tab**; **Esc** closes
  the list.
- A long list is shown a page at a time. Type `(more)` for the next page.
- `(clear)` clears the screen. `(exit)`, `(quit)` or **Ctrl+D** leaves.
- Set the `NO_COLOR` environment variable to turn colour off.

## Running a file

Put code in a file, say `hello.lsp`:

```lisp no-run
(define name (if (empty? *args*) "world" (first *args*)))

(System.Console:WriteLine (System.String:Concat "Hello, " name))
```

Then give its path, followed by any arguments, which the program finds as strings in `*args*`:

```sh
dotnet run --project src/Lispish -- hello.lsp Ada
```

A file prints only what it is told to: the values of its expressions are not shown. It exits with status 1 if there
is an error.

## Next

[S-expressions](s-expressions.md) starts on the language itself.
