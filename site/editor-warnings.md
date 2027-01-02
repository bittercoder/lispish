# Editor warnings

The [language server](editor-setup.md) finds some mistakes without running your code, and reports them along with
parse errors. [`lispish check`](tools.md) reports the same errors and warnings in a terminal. It leaves out hints, such
as unused names.

```lisp no-run
(defn area [(width :type Number) (height :type Number)] (* width height))
(area 2)   ; warning: The function area takes 2 arguments but is given 1
```

It's cautious, so a file with no warnings can still use a name that isn't defined.

| Code | Reports | Severity |
| --- | --- | --- |
| `undefined-symbol` | A name that isn't defined | warning |
| `wrong-arity` | A call with the wrong number of arguments | warning, error in strict mode for a .NET member |
| `wrong-keyword` | A keyword that the function does not take, or the same one twice | warning |
| `wrong-type` | A value that [a parameter's type](typed-parameters.md#before-it-runs) refuses | error |
| `may-be-nil` | In [strict mode](strict-mode-values.md#values-that-may-be-nil), a value that may be `nil` where `nil` isn't taken | error |
| `other-case` | In [strict mode](strict-mode-values.md#another-member-of-an-or), a value of a declared `(or ...)` of which only some members are taken | error |
| `nil-lookup` | In [strict mode](strict-mode-values.md#values-that-may-be-nil), the `nil` of a lookup such as `first` or `get` where `nil` isn't taken | error |
| `argument-rule` | A call that breaks a [rule between arguments](argument-rules.md) | error |
| `not-pure` | A function that is [declared pure](effects.md#saying-a-function-is-pure) and isn't | error |
| `dosync-effect` | An effect in `dosync` that [a retry repeats](effects.md#in-a-transaction) | warning |
| `declarations-differ` | Two packages [declare different effects](dotnet-effects.md#type-packages) for a .NET member | warning |
| `unknown-type` | A type that doesn't exist | error for a parameter's type, otherwise warning |
| `unknown-member` | A [.NET member](#net-members) or static member that doesn't exist | warning, error in strict mode |
| `bad-form` | A [form that would fail](#forms-and-modules) when it runs | warning, or error for an [old form](upgrading-earlier.md#from-05) |
| `strict` | What [strict mode](strict-mode.md), on by default, reports | error |
| `shadowed-form` | A definition that hides a [built-in form](names.md#built-in-forms) | warning |
| `unknown-field` | A field name that `with` is given and the record does not have | error |
| `shadowed-type` | A record, enum, import or other type of yours named as a [built-in type](type-names.md) is. `lispish/List` still means the built-in one | warning |
| `clashing-import` | Two `import`s of different types that give the same name. Add `:as` to one | error |
| `type-spelling` | C#'s `int`, `long`, `string` or `bool` as a type, where Lispish writes `Int32`, `Int64`, `String` or `Boolean` | warning |
| `module` | A `require` of something that isn't there | warning |
| `unawaited-task` | A call to an async function whose task is dropped | warning |
| `deprecated` | A use of a [deprecated name](deprecating.md) | warning |
| `flow` | A problem in a [flow or pipeline](flows.md#in-the-editor)'s wiring | error |
| `unused` | An unused local or private definition | hint |

You can change a severity, or turn one `off`, in the [settings](editor-setup.md#settings). Flow problems are reported
with codes that start `flow-`, such as `flow-unbound-input`. A merge of one input is only a warning.

Some warnings come with a quick fix, such as the name you probably meant. Parse errors have them too.

## .NET members

Where the type of a value is known, `(.Member value ...)` is checked against it. A member that doesn't exist is
`unknown-member`, and a number of arguments that no overload takes is `wrong-arity`. Arguments of a type that no
overload takes are `wrong-type`:

```lisp no-run
(defn shout [(name :type String)] :returns String
  (.ToUper name))   ; warning: String has no public instance member named ToUper
```

[Strict mode](strict-mode.md) is on by default, and it counts these mistakes as errors. Without it they're warnings.

The parts of a [chain](dotnet.md) such as `name?.Trim.Lenght` are checked the same way.

What a member returns is known too, so `(.Length name)` can't be given where a `String` is wanted.

This covers strings, numbers, Booleans, characters, and .NET structs and sealed classes from `System` namespaces. Other
types may have subclasses with more members, so they're left until the program runs. So is a file that imports a
namespace from outside `System`, which may add extension methods. The imports of a file that loads another count
for both.

## Names

### Undefined names

A name is reported if it isn't a local, isn't defined in the file or brought in by `require` or `load`, and isn't part
of the language. Dotted names are taken to be .NET types. Quoted data isn't checked.

A capitalized name such as `Total` is reported only where it has to be a value. That's a function's argument, what `def`
gives a name, the body of a `defn`, or a name on its own at the top level. It isn't reported if .NET or any file of your
project has something by that name.

A file gets no undefined-name warnings if the server can't know what it brings in. That happens with a plain `require`
of a file it can't find, or a `load` inside a function or of a computed path.

The names that `lispish-web` adds, such as `defendpoints`, `serve` and `ok`, are known when a file in the workspace has
a `defendpoints` form, or requires or loads `web.lsp`.

### Unused names

Unused parameters aren't reported. A definition is reported if it's a function, value, macro or record that is private
and unused. It's private when it's in a module that doesn't export it.

A file that isn't a module makes everything global, so none of its definitions are reported. `main` is never reported,
and neither is a name that starts with `_`.

## Arguments and .NET names

The server checks argument counts for your functions, macros, generic and protocol functions, records, and the
constructors and static methods of your classes. It also checks many of the language's own functions, such as `first`
and `count`. It doesn't check instance methods or calls that use `~@`.

`swap!`, `commute!`, `send` and `send-off` call the function that you give them with the current value, followed by your
other arguments. The server reports one of your functions, or a `fn`, that takes another number:

```lisp no-run
(defn add [(a :type Integer) (b :type Integer)] (+ a b))
(def total (atom 0))
(swap! total add)   ; error: add takes 2 arguments
```

For .NET, only types in the `System` namespaces are looked up, in the .NET that the server runs on. Other namespaces,
short names such as `Math`, and generic types are left alone. Missing static members of your own classes are reported
too.

The class that `new` is given is checked even when it has no dot. `(new Nope)` is reported, and so is
`(new StringBuilder)` in a file that doesn't import `System.Text.StringBuilder`.

```lisp no-run
(System.Math:Cube 2)   ; warning: 'System.Math' has no public static member 'Cube'
```

Nothing written inside a vector, map or set is checked, such as the call in `{:total (car 1 2)}`.

## Forms and modules

The server reports these because each one is an error when the code runs:

- a built-in form that isn't written as it has to be, such as `(if)`, `(def 1 2)` or a repeated parameter
- `await`, `<!` or `>!` inside a `fn`, a `lazy-seq` or a plain function
- a `require` or `load` of a file or module that doesn't exist
- a name that a module doesn't export

```lisp no-run
(let [(x 1)] x)   ; warning: this name and value are in a list of their own
```

`lispish check` words the first two as running the program would. A form isn't checked where its name might be yours:
when it's a local, or when you define it. The server also skips a form that you could redefine if it can't see
everything the file brings in.

`defun` gets one warning, with a quick fix that writes the function with `defn`.

## Macros

The server can see into your macro if its whole body is one quasiquoted template that unquotes only its own parameters.
It can't have a docstring.

```lisp
(defmacro my-let1 [name value & body]
  `(let [~name ~value] ~@body))

(my-let1 x 2 (* x x))
;=> 4
```

Uses of such a macro are checked as if written out. What's inside calls of any other macro goes unchecked. A top-level
call of one might define anything, so it turns off `undefined-symbol` for that file.

The list of names that a package's extension adds doesn't say which of them are functions. So nothing given to any of
them is checked, including a mistyped name.

## Dropped tasks

A function defined with `defn-async` returns a task. The server warns when a statement in a `defn-async` or
`fn-async` body calls one without `await`, because nothing waits for the task. This is like CS4014 in C#.

```lisp
(defn-async handle [(name :type String)] name)

(defn-async run [] :returns String
  (handle "a")            ; reported: nothing waits for this task
  (await (handle "b")))
```

Wrap the call in `await`, or keep the task with `def`. The server only looks at statements of the body and only at
functions defined in the same file. Returning a task from a plain function or passing one to a call isn't reported.
