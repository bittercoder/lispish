# Formatting code

The formatter re-indents Lispish code and tidies its spacing. In the examples on these pages, the **Format** button
runs it with a width of 60.

```lisp
(print (format-code "(defn double [x]\n(* x 2)\n)"))
;out> (defn double [x]
;out>   (* x 2))
```

It keeps your comments, your line breaks and the spelling of each value. It reduces a run of blank lines to one and
moves closing brackets up to the line of what they close.

## Breaking long lines

`format-code` takes code as a string and returns it formatted. With `:width`, it also breaks longer lines where the
forms allow it. It never joins lines.

```lisp
(print (format-code "(list 100 200 300 400)" :width 16))
;out> (list 100
;out>       200
;out>       300
;out>       400)
```

Text that doesn't parse is an error:

```lisp
(format-code "(+ 1")
;error> Unterminated list
```

## Command line and REPL

`lispish fmt` formats files. It takes files and folders, and formats the `.lsp` files under a folder. It passes over hidden files and
folders, `bin`, `obj`, `node_modules` and [published folders](publishing.md). From a
[source checkout](getting-started.md):

```sh
dotnet run --project src/Lispish -- fmt examples
```

```text
lispish fmt [--width columns] [--check] [file or folder ...]
```

It rewrites the files that need it and prints their names. With no files, it formats standard input to standard
output. A file that isn't UTF-8 is left alone.

With `--check` it changes nothing, so you can use it in a build. The exit status is:

| Status | Meaning |
| --- | --- |
| 0 | Done, or with `--check`, everything is formatted |
| 1 | With `--check`, something isn't formatted |
| 2 | A file couldn't be read or parsed, or the arguments were wrong |

In the [terminal REPL](getting-started.md), `(fmt)` shows your last input formatted and `(fmt "file.lsp")` shows a
file. Both use a width of 80 unless you give one, as in `(fmt 60)` or `(fmt "file.lsp" 60)`. Neither writes to a file.
[Editors](editor-features.md#changing-code) can format too.

## Layout

The arguments of a call line up under the first one. `if`, `and`, `or` and `cond` are laid out like calls.

```lisp
(def total (+ 1
              2
              3))
total
;=> 6
```

A form with a body, such as `defn`, `let`, `when`, `fn` or `defclass`, indents the body by two. A list of data,
such as the bindings of a `let`, lines up under its first item.

```lisp
(defn sum-to [(n :type Integer)] :returns Integer
  (let [previous (- n 1)
        rest (if (= n 0) 0 (sum-to previous))]
    (+ n rest)))

(sum-to 4)
;=> 10
```

Vectors, maps and sets line up under their first item too. With a width, a map breaks between one entry and the next:

```lisp
(print (format-code "(def user {:name \"Ada\" :born 1815})" :width 24))
;out> (def user
;out>   {:name "Ada"
;out>    :born 1815})
```

A docstring or parameters that you put on the line after a `defn`'s name are indented by two, like the body:

```lisp
(print (format-code "(defn area\n\"Of a circle.\"\n[r]\n(* 3 r r))"))
;out> (defn area
;out>   "Of a circle."
;out>   [r]
;out>   (* 3 r r))
```

A macro defined in the same file with a `& body` parameter is treated as having a body. So is any name that starts
with `def` or `with-`. Other macros from other files are laid out as calls.

A line stays too long if nothing on it can be broken, such as a long string. Comments aren't wrapped. A comment after
code keeps the space before it, so comments you lined up in a column can move apart when the code is re-indented.
