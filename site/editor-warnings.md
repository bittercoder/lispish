# Editor warnings

As well as parse errors, the [language server](editor-setup.md) reports mistakes that it can find without running
your code. It is cautious, so a file with no warnings is not proof that every name is defined.

| Code | Reports | Severity |
| --- | --- | --- |
| `undefined-symbol` | A name that is not defined | warning |
| `wrong-arity` | A call with the wrong number of arguments | warning |
| `unknown-type` | A .NET type that does not exist | warning |
| `unknown-member` | A static member that does not exist | warning |
| `unawaited-task` | A call to an async function whose task is dropped | warning |
| `flow` | A [flow or pipeline](flows.md#in-the-editor) that would be refused or has a loose end: an unbound input, a repeated id, a wrong number of inputs, an unread output, a cycle | error |
| `unused` | An unused local, or an unused private definition | hint |

Change a severity, or turn one `off`, with the [settings](editor-setup.md).

## Undefined names

A name is reported if it is not a local, not defined in the file or brought in by `require` or `load`, and not part
of the language. Dotted and capitalised names are taken to be .NET types, and quoted data is not checked.

Where the server cannot know what a file brings in, it reports no undefined names in it: a plain `require` of a file
it cannot find, or a `load` inside a function or of a path that is worked out.

The names that `lispish-web` adds, such as `defendpoints`, `serve` and `ok`, are known when some file in the
workspace has a `defendpoints` form, or requires or loads `web.lsp`.

## Arguments

Calls are checked against functions, macros, generic and protocol functions, records, and the constructors and static
methods of your classes. Instance methods are not checked, as an object's class is not known from the text. Nor are
calls with `,@` arguments.

```lisp
(define (area width height) (* width height))
(area 2)
;error> takes 2 argument(s) but was given 1
```

## .NET names

Only types in the `System` namespaces are looked up, in the .NET that the server runs on. Other namespaces, short
names such as `Math`, and generic types are left alone.

```lisp
(System.Math:Cube 2)
;error> Cube
```

## Macros

The server can see into your macro if its whole body is one quasiquoted template that unquotes only its own
parameters:

```lisp
(defmacro my-let1 (name value & body)
  `(let (,name ,value) ,@body))

(my-let1 x 2 (* x x))
;=> 4
```

Uses of such a macro are checked as if written out. Other macros are not looked into: what is inside their calls goes
unchecked, and a top-level call of one, which might define anything, turns off `undefined-symbol` for that file.

## Dropped tasks

A call to a function that the file defines with `define-async` gives a task. If it is a statement of a `define-async`
or `async-lambda` body, and so is either returned without `await` or dropped when it is not the last, nothing waits
for it, as with CS4014 in C#. Wrap it in `await`, or keep it with `define`.

```lisp
(define-async (run)
  (handle "a")   ; reported: a task that nothing waits for
  (await (handle "b")))
```

Only statements of the body are looked at, and only functions defined in the same file. Returning a task from a plain
function, or passing one on in a call, is not reported, as that may well be meant.

## Unused names

Unused parameters are not reported. A definition is private, and so reported if unused, when it is a function, value,
macro or record in a module that does not export it. A file that is not a module makes everything global, so nothing
in it is reported. `main` is never reported, and nor is any name that starts with `_`.
