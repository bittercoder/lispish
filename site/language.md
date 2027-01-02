# The language in depth

This section is your map of Lispish once you've got a *REPL* open, where you type code and see the result. It starts with the shape of code, moves on to how you
model and check data, and then to splitting a program into files. If you haven't run any Lispish yet, start with the
[tutorial](learn.md).

If you're new to Lisps, you don't need to read it straight through. Start with the basics. Pick up types and errors as
your functions grow. Treat modules and macros as tools for when your program gets bigger or you notice repetition.

## Basics

### Syntax and evaluation

Lisp code looks different from C#, so read these first. An [s-expression](s-expressions.md) is a value such as `42`, or a list
of s-expressions in parentheses. A [form](forms.md) is an s-expression that's meant to be run. In `(+ 1 2)`, the first
item says what to do.

Then learn to give things [names](names.md) and to define [functions](functions.md). Those four pages are enough to read
most code. In this one, `(cups :type Integer)` says that `cups` is a whole number:

```lisp
(defn price [(cups :type Integer)]
  (* cups 3))

(price 2)
;=> 6
```

Three more pages can wait. [Naming conventions](naming-conventions.md) helps your names match the built-in ones.
[Destructuring](destructuring.md) unpacks a value into several names. [Quoting](quoting.md) treats code as data, which
you'll need for macros, covered last.

### Everyday building blocks

You'll use these in most programs. Read each one when you need it.

- **Values.** What you can write directly: [values](values.md), [numbers](numbers.md),
  [strings and characters](characters.md), [keywords](keywords.md) and [lists](lists.md). Read
  [true, false and nil](truth.md) early, because a condition must be `true` or `false`.
- **Decisions.** [Conditionals](conditionals.md) choose between branches. [Pattern matching](pattern-matching.md)
  chooses by the shape of a value and names its parts. It can also look [inside values](matching-data.md) and use
  [your own patterns](custom-patterns.md).
- **Functions and repetition.** Pass [functions as values](lambdas.md), write nested calls as
  [pipelines](pipelines.md), and repeat work with [loops and recursion](recursion.md).
- **Collections.** [Sequences](sequences.md) are anything you read one item at a time, and
  [collections](collections.md) hold your data. [Lazy sequences](lazy.md) compute items only when they're read. You can
  also [use LINQ](linq.md).
- **Text.** [Building strings](strings.md) starts with `str`. For layouts, there's
  [interpolation](interpolation.md), [format](format.md) and [fstr](fstr.md). To split text or read a file, see
  [text and files](text-and-files.md).

## Types, records and errors

These pages help when a wrong value turns up far from the mistake that caused it, or when loose maps and lists stop
being clear enough.

### Types

Types are optional. When you write one on a parameter, a wrong value is reported at the call. Read
[types and type safety](types.md), then [types on parameters](typed-parameters.md). The
[types tutorial](types-tutorial.md) adds types to a program a step at a time.

Later, look up what you need:

- [Which types you can write](type-names.md), and how to [ask the REPL about them](asking-about-types.md).
- Limit what a value may be with [sets of values](value-sets.md), [collection shapes](shapes.md) or
  [constraints](constraints.md). [Rules between arguments](argument-rules.md) cover arguments that depend on each other.
- Accept one of several types with [choices](choices.md), and [check values](checking-values.md) that arrive from
  outside, such as parsed JSON. A choice takes a value as it is, while a union wraps it in a named case.
- Relate types to each other with [type variables](type-variables.md) and [computed types](computed-types.md).
- [Strict mode](strict-mode.md), on by default, reports code whose types can't be told before it runs.
- An [effect](effects.md) is what a function does besides returning a result, such as printing. Lispish works it out
  from your code, and you can [describe .NET calls](dotnet-effects.md).

### Records and dispatch

A [record](records.md) groups named values, such as a drink's name and size. A [union](unions.md) is for a value that's
one of a fixed set of cases, such as a payment that was paid or refused. Unions can also be
[generic](generic-unions.md), or made of [.NET types](union-types.md), and a [closed class](closed-classes.md) can only
be extended where it's defined. Unions of .NET types and closed classes need .NET 11.

*Dispatch* means choosing which code to run from the values you pass. [Generic functions](generics.md) do that from the
types of the arguments, and [protocols](protocols.md) group the functions a type implements.
[Metadata](metadata.md) attaches facts to a definition for code and tools to read, such as a version.

### Errors and resources

Errors are .NET exceptions. Start with [throwing and catching](errors.md). To get more from a failure, read
[error messages](error-messages.md), [raising your own errors](raising-errors.md) and
[your own exceptions](exceptions.md). Programs and agents can read [errors as JSON](errors-as-json.md).
[Cleaning up](resources.md) shows how to close files and streams even when something throws.

## Modules

Once a program spans several files, two of them may want the same name. A [module](modules.md) is a file whose names are
private unless it exports them, so they don't collide. [Loading modules](loading.md) covers when a file runs and how to
reload it. [Deprecating a name](deprecating.md) warns callers before you remove something they use.

## Macros

This part is advanced, and you can write many programs without defining a macro. A *macro* is a function that writes
code. Use one when a function can't do the job.

Suppose you want to run an expression twice. A function receives only the expression's value, so the expression has
already run, once. A macro receives the expression itself:

```lisp
(defmacro twice [form]
  `(do ~form ~form))

(macroexpand-1 '(twice (println "hi")))
;=> (do (println "hi") (println "hi"))

(twice (println "hi"))
;out> hi
;out> hi
```

Here `form` is the code `(println "hi")`. The backquote starts a *template*, which is the code the macro returns.
`~form` puts that code into the template. It appears twice, and `do` runs both copies in order.

`macroexpand-1` shows the new code without running it. The `'` passes the call to it as written.

Read [writing macros](macros.md) first, then [templates and names](templates.md). When your macro's calls have several
parts, see [taking arguments apart](macro-arguments.md). To report wrong calls clearly, declare the
[macro's shape](macro-shapes.md), and optionally [its types](typed-macro-shapes.md).
