# Formatting code

The formatter re-indents code and tidies its spacing. It keeps your comments, your line breaks and the way you spelt
each value. Blank lines are reduced to one, and closing brackets move up to the line of what they close.

With a width, it also breaks lines that are longer, where the forms allow it. It never joins lines.

## Using it

| Where | How |
| --- | --- |
| Command line | `lispish fmt [--width columns] [--check] [file or folder ...]` |
| Lispish | `(format-code text)` or `(format-code text :width 80)`, which give a string |
| Terminal REPL | `(fmt)` shows the last input formatted; `(fmt "file.lsp")` a file. Either takes a width, else 80 |
| Browser | the **Format** button, which uses a width of 60 |

From the source, the command is `dotnet run --project src/Lispish -- fmt src`.

`lispish fmt` rewrites the files it is given, and the `.lsp` files in folders, and names those it changed. With no
files it formats standard input. With `--check` it changes nothing, and exits with 1 if anything is not formatted, so
it can be used in a build. It exits with 2 if a file could not be read or parsed. `(fmt)` never writes to a file.

## Layout

A call's arguments line up under the first:

    (some-function first-argument
                   second-argument)

`if`, `and`, `or` and `cond` are laid out like calls. A form with a body, such as `define`, `let`, `when`, `lambda` or
`defclass`, has its body indented by two:

    (define (sum-to n)
      (if (= n 0)
          0
          (+ n (sum-to (- n 1)))))

A list of data, such as the bindings of a `let`, lines up under its first item:

    (let (a 1
          b 2)
      (+ a b))

A macro in the same file whose last parameters are `& body` is treated as having a body, as is any name that starts
with `def` or `with-`. Macros from other files are otherwise laid out as calls.

## Limits

- A line stays too long if nothing on it can be broken, such as a long string. Comments are not wrapped.
- Comments after code keep the space before them, so ones lined up in a column can move apart when code is
  re-indented.
