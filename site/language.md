# The language in depth

These pages describe each part of the language, from how code is written to macros and modules. A macro, for example,
is a function that writes code.

```lisp
(defmacro twice [form]
  `(do ~form ~form))

(twice (println "hi"))
;out> hi
;out> hi
```

## Basics

[S-expressions](s-expressions.md) and [forms and evaluation](forms.md) say how code is written and run. Then come
[names](names.md), [functions](functions.md) and [quoting](quoting.md).

[Values](values.md), [conditionals](conditionals.md), [sequences](sequences.md) and [strings](strings.md) cover everyday
code.

## Macros

[Writing macros](macros.md) introduces them. [Templates and names](templates.md) and
[taking arguments apart](macro-arguments.md) go further.

## Types and errors

[Types and type safety](types.md) says what a type is and how to write one on a function.
[Records](records.md) name a bundle of values, and [unions](unions.md) describe a value that is one of a fixed set of
cases. [Choices](choices.md) take a value of any of several types. [Generic functions](generics.md) and [protocols](protocols.md) choose what to run from the types of the
arguments. [Throwing and catching](errors.md) covers exceptions.

## Modules

A [module](modules.md) is a file with names of its own. [Loading modules](loading.md) and
[deprecating](deprecating.md) cover how others use it.
