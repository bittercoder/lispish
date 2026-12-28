# Getting started

Welcome! You can try Lispish right here in your browser, chat with it in a terminal, or point it at a file. Start with
whichever sounds fun.

## Play with the examples

Every example on this site is a little editor, so go ahead and poke at it. It runs when you first scroll to it, and
again each time you change it and pause. **Reset** puts the original back, so you can't break anything.

```lisp
(def greeting "Hello")
;=> greeting

(println greeting "tea lovers")
;out> Hello tea lovers

(+ 1 2 3)
;=> 6
```

Try changing the greeting, or add a few more numbers to the sum.

You don't have to count brackets. [Parinfer](parinfer.md) adds the closing ones for you as you type, working from your
indentation. It starts helping once Lispish has loaded. **Ctrl+]** adds any missing brackets.

In the code, `;=>` shows the value to expect, `;out>` a printed line and `;error>` part of an error message. An error
stops the run, so nothing after it happens:

```lisp
(/ 1 0)
;error> Division by zero
```

### Good to know

- The first visit downloads Lispish itself, about 10 MB.
- Each example starts fresh and can't see the others. To build something up step by step, use the
  [Playground](repl.md)'s REPL mode.
- Written a loop that never ends? A run started by typing gives up after a while. **Ctrl+Enter** (**Cmd+Enter** on a
  Mac) runs without that limit, and **Stop** appears after two seconds.
- The browser has no packages, new threads, web servers or access to your disk, and deep
  [recursion](recursion.md#recursion-that-is-too-deep) runs out of room sooner. See
  [browser limitations](browser.md).

## Installing

Ready to take it home? With the [.NET 10](https://dotnet.microsoft.com/download/dotnet/10.0) or
[.NET 11](https://dotnet.microsoft.com/download/dotnet/11.0) SDK, one command installs Lispish:

```sh
dotnet tool install --global lispish
```

Then `lispish repl` starts a REPL. [Installing a release](installing.md) also covers the web tool and container images.

Like to tinker? You can run it from source instead, which needs Git too:

```sh
git clone https://github.com/bittercoder/lispish.git
cd lispish
dotnet run --project src/Lispish
```

On .NET 10, add `-p:LispishFramework=net10.0` to each `dotnet` command. That build can't define a
[union of .NET types](union-types.md).

## Chat with the REPL

The *REPL* reads what you type, runs it and prints the answer. It's a great place to try out an idea.

```repl
> (defn square [x] (* x x))
square
> (square 12)
144
> (exit)
```

It has a few tricks to save you typing:

- Unfinished input carries on to the next line, and [Parinfer](parinfer.md) fills in closing brackets here too. Set
  `LISPISH_PARINFER=off` if you'd rather do it yourself.
- Suggestions pop up as you type. Choose with **Up** and **Down**, take one with **Tab**, or press **Esc** to close
  the list.
- **Up** and **Down** also bring back earlier input.
- Made a typo? When an error offers a fix, `(fix)` applies it and runs the code again. With several fixes, pick one
  with `(fix 1)` or `(fix 2)`.
- Long lists arrive 50 items at a time, and `(more)` shows the next batch.
- `(clear)` tidies the screen. `(exit)`, `(quit)` or **Ctrl+D** on an empty line says goodbye.
- Set the `NO_COLOR` environment variable if you prefer it without colour.

[Editing at the REPL](repl-editing.md) has all the keys and commands.

## Run a file

Time to write a program. Save this as `hello.lsp`:

```lisp no-run
(def name (if (empty? *args*) "world" (first *args*)))

(println "Hello," name)
```

Run it, and pass it a name. The program finds its arguments, as strings, in `*args*`.

```sh
lispish hello.lsp Ada
```

It greets Ada. Leave the name off and it greets the world. From source, the command is
`dotnet run --project src/Lispish -- hello.lsp Ada`.

A file prints only what your code prints, not the value of each expression. If something goes wrong, you get the error
and exit status 1. `lispish --help` lists what else the command can do, and `lispish --version` (or `(lispish-version)`
in code) says which version you have.

Next stop: [your first REPL session](tutorial-repl.md).
