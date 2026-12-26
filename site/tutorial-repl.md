# Your first REPL session

The *REPL* reads what you type, runs it and prints the result. It's the quickest way to try things on your own machine.
[Install Lispish](installing.md) first, then start it:

```sh
lispish repl
```

To run from the source instead, see [getting started](getting-started.md#installing).

## Type an expression

The operator comes first, inside the parentheses. Define a name and use it:

```repl
lispish> (define price 3)
price
lispish> (* price 4)
12
```

## Fix a mistake

Spell a name wrongly and the error shows where. When there's an obvious correction, `(fix)` runs it.

```repl
lispish> (* prise 4)
error: Unbound symbol
  ┌─ input:1:4
  │
1 │ (* prise 4)
  │    ^^^^^ nothing is named prise

Did you mean price?

    (* price 4)

(fix) makes that change and runs it.
lispish> (fix)
    (* price 4)
12
```

## Look something up

`(doc name)` shows how a function is written and what it does. Press **Tab** to take a suggested name as you type.

```repl
lispish> (doc map)
(map f coll & colls)
Gives a lazy sequence of f called with each item of coll. With more colls, f is given one item from each, until the shortest runs out.
nil
```

Leave with `(exit)`. The [other keys and commands](getting-started.md#using-the-terminal-repl) are worth a look. Next,
[values and names](tutorial-values.md).
