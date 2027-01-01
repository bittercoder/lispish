# Your first REPL session

The *REPL* reads what you type, runs it and prints the result. You can try a line of code without making a file.
[Install Lispish](installing.md) first, then start it:

```sh
lispish repl
```

To run from the source instead, see [getting started](getting-started.md#installing).

## Type an expression

An *expression* is a piece of code that has a value. The operator comes first, inside the parentheses.
`(def price 3)` gives the value 3 the name `price`, and the REPL prints the name. `(* price 4)` multiplies it by 4.

```repl
> (def price 3)
price
> (* price 4)
12
```

## Fix a mistake

If you misspell a name, the error underlines it. When the error suggests a correction, type `(fix)` to run it.

```repl
> (* prise 4)
error: Unbound symbol
  ┌─ input:1:4
  │
1 │ (* prise 4)
  │    ^^^^^ nothing is named prise

Did you mean price?

    (* price 4)

(fix) makes that change and runs it.
> (fix)
    (* price 4)
12
```

## Look something up

`(doc name)` shows how a function is written, the types it takes and returns, and what it does. Here it describes
`map`, which calls a function on each item of a list. You don't need to read the `Types` line yet. The last line,
`nil`, means that `doc` itself returned no value.

When the REPL suggests a name as you type, press **Tab** to take it.

```repl
> (doc map)
(map f coll & colls)
Types: f (fn [A] R), coll (or (Seq A) nil), colls (or Seq nil). Returns (LazySeq R).
Gives a lazy sequence of f called with each item of coll. With more colls, f is given one item from each, until the shortest runs out.
nil
```

Leave with `(exit)`. The [other keys and commands](getting-started.md#chat-with-the-repl) are listed in Getting started. Next,
[values and names](tutorial-values.md).
