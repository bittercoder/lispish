# Formatting code

The formatter re-indents code and tidies its spacing. It keeps your comments, your line breaks and the way you spelt
each value. Runs of blank lines are reduced to one, and closing brackets move up to the line of what they close.

With a width, it also breaks lines that are longer, where the forms allow it. It never joins lines.

## In the browser and from Lispish

In the examples on these pages, the **Format** button lays the code out to a width of 60.

`format-code` takes code as a string and gives it back formatted. `:width` sets the width; without it, no line is
broken.

```lisp
(print (format-code "(define (double x)\n(* x 2)\n)"))
;out> (define (double x)
;out>   (* x 2))

(print (format-code "(list 100 200 300 400)" :width 16))
;out> (list 100
;out>       200
;out>       300
;out>       400)
```

Text that does not parse is an error:

```lisp
(format-code "(+ 1")
;error> Unterminated list
```

## Command line

`lispish fmt` formats files. From a [source checkout](getting-started.md), format a file, or every `.lsp` file in a
folder and the folders inside it, with:

```sh
dotnet run --project src/Lispish -- fmt examples
```

The arguments after `fmt` are:

```text
lispish fmt [--width columns] [--check] [file or folder ...]
```

It rewrites the files that need it and prints their names. With no files, it formats standard input to standard
output:

```sh
echo '(f a
b)' | dotnet run --project src/Lispish -- fmt
```

With `--check` it changes nothing, so it can be used in a build. It exits with:

| Status | Meaning |
| --- | --- |
| 0 | Done, or with `--check`, everything is formatted |
| 1 | With `--check`, something is not formatted |
| 2 | A file could not be read or parsed, or the arguments were wrong |

## Terminal REPL

In the [terminal REPL](getting-started.md), `(fmt)` shows the last thing you entered, formatted, and
`(fmt "file.lsp")` shows a file. Either takes a width, as in `(fmt 60)` or `(fmt "file.lsp" 60)`, and uses 80 without
one. `(fmt)` never writes to a file.

[Editors](editor-setup.md) can format too.

## Layout

A call's arguments line up under the first. `if`, `and`, `or` and `cond` are laid out like calls.

```lisp
(define total (+ 1
                 2
                 3))
total
;=> 6
```

A form with a body, such as `define`, `let`, `when`, `lambda` or `defclass`, has its body indented by two. A list of
data, such as the bindings of a `let`, lines up under its first item.

```lisp
(define (sum-to n)
  (let (previous (- n 1)
        rest (if (= n 0) 0 (sum-to previous)))
    (+ n rest)))

(sum-to 4)
;=> 10
```

A macro in the same file whose parameters end with `& body` is treated as having a body, as is any name that starts
with `def` or `with-`. Macros from other files are otherwise laid out as calls.

## Limits

- A line stays too long if nothing on it can be broken, such as a long string. Comments are not wrapped.
- Comments after code keep the space before them, so ones lined up in a column can move apart when code is
  re-indented.
