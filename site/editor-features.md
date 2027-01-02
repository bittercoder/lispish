# Editor features

The [language server](editor-setup.md) helps you write, read and change Lispish code without running it. What you see
depends on which of these features your editor supports.

## Writing code

- **Problems** appear as you type: parse errors with a hint, and [warnings](editor-warnings.md) about names, calls and
  .NET types.
- **Completion** offers built-in names, .NET types and members, your definitions, `alias/` for a module's exports,
  the static members of your classes (`Class:`), local names and keywords such as `:refer`. The chosen item shows its
  signature and documentation.
- **Completion from types** offers the members of a value after `(.` and its keys after `(:`, as in `(:| order)` with
  the cursor at `|`. In `match`, `case` and `=` it offers the cases or values that the other side can have. At an
  argument, names whose type fits the parameter come first. This needs a type that's declared or can be inferred.
- **Parameter help** shows the function you're calling after a space or `(`, and marks the current parameter. It covers
  special forms and the forms inside `defclass`, `definterface` and `reify`. A function held in a parameter or `let`
  has it only where its type is `(fn ...)`.
- **Named parameters** are shown as options with their defaults, as in `(connect host [:port 80] [:secure secure])`.
  The option you're writing is marked, and typing `:` offers their keywords.
- **Calls that pass arguments on** show the other function's parameters. After `(spawn supervisor `, you see what
  `supervisor` takes. This works for `spawn`, `spawn-link`, `spawn-monitor` and `child`.
- **Types** are suggested where you write one, such as a `property`, a return type, `new`, `cast` or after `:type` on a
  parameter. Your own types, `String`, `Integer` and `Boolean` come first. The words a [type](typed-parameters.md) is built from have their own parameter help, as in
  `(Integer [:min n] [:max n])`.
- **Values** of a parameter that [takes a set](value-sets.md) are offered at the argument, with their descriptions.
  Parameter help lists them too.
- **Class bodies** offer `property`, `method`, `static`, `constructor`, `event`, `:extends`, `:implements` and
  `:meta` when you type `(`.
- **Types** are filled in from what you've written. In `(->> orders (map ` the function is shown as taking an `Order`.
  The .NET overloads that can still fit come first.
- **Inherited members** are offered inside `:implements` and `:extends`. Parameter help shows what each one takes and
  returns, and lists the members an interface still needs. A method you declare in `definterface` shows its parts.
- **Parameter names** are shown before the arguments of calls. They're left out for `& rest` parameters and when the
  argument has the same name.
- **Coloring** tells functions, macros, variables, parameters and types apart, if your color theme does.

## Reading code

- **Hover** shows the first line of your definition. For a built-in it shows the signature and documentation,
  and for a [protocol](protocols.md)'s function its parameters and which protocol it's in.
  Over a [marked problem](editor-warnings.md), such as a value of the wrong type, it also shows the value found and
  what was wanted.
- **Go to definition**, **find references** and highlighting respect scope, so a local and a global with the same name
  are told apart. Quoted text isn't searched, and .NET members aren't followed.
- **Go to type definition** goes from a value to where its type is declared. In `(defn area [(s :type Shape)] s)`,
  it goes from `s` to the `defunion` of `Shape`. The type can be declared or inferred.
- **Outline** lists a file's definitions. **Symbol search** covers the workspace and finds names that contain your
  letters in order.
- **Reference counts** appear above definitions. In VS Code, click one to list the references.
- **Call hierarchy** shows what calls a function, macro, method or record constructor, and what it calls.
- **Folding** and **expand selection** follow lists, strings and comments.
- **Flows** have a lens above each [`flow` or `pipeline`](flows.md#in-the-editor) form that shows its graph. Problems
  in the wiring are reported, and node ids have hover, definition and completion.

## Changing code

- **Format** a document or a selection, laid out as [`lispish fmt`](formatter.md) does. A selection formats the whole
  top-level forms it touches.
- **Format as you type** indents each new line and formats a top-level form when you close it. In VS Code, turn on
  `editor.formatOnType`.
- **Rename** a local in its scope, or a global everywhere it's used, including export lists and importing files.
- **Quick fixes** put right what an error or warning found, such as a missing `)` or a misspelt name. You can also
  add a definition to a module's export list, or format just the form you're in.
- **Write a function** from a call of a name that isn't defined. For `(area width "cm")`, the quick fix writes
  `(defn area [width (a :type String)] nil)` above the form that calls it, with the types of the arguments where they're known.
- **Declare parameter types** from what a function does with them. With the cursor on the name or parameters of
  `(defn make-point [x y] (Point x y))`, where `Point` is a record with typed fields, the action gives `x` and `y` the types
  of those fields. A parameter is left alone if the function tests it, assigns it or only sometimes passes it on.
- **Write a match** for a value that can be one of several things. Put the cursor on `s`, where it's a `Shape`, and the
  action replaces `s` with a `match` on it that has a clause for each case. Each result starts as `nil`.

A [built-in module](loading.md#built-in-modules) such as `lispish.frames` has completion, hover and parameter help. It
has no file, so you can't go to its definitions, find references or rename them.

A rename that would change what some code means is refused. So is renaming a built-in, keyword, literal, .NET name or
a name that a module doesn't export.

Two programs can `load` the same file, and each can define a name that the file uses. The editor refuses to rename that
name in one program, as the other would no longer run. A quick fix is often a guess, so check it. The editor marks one as preferred
only when nothing else could have been meant.

A file is read one top-level form at a time, so a definition that you haven't finished doesn't stop help with the rest
of the file. It keeps its own parameter help. Rename and references need the whole file to parse.

## Type aliases

A name that [`import`](dotnet-types.md#import) gives to a .NET type works like your other definitions. It has completion, hover,
go to definition, references and rename. Members are offered after `Alias:` and `Alias.`.

The editor only reads an `import` written at the top level of a file, or of a file that you `require`. It doesn't see
one that's inside a function or made by a macro. An `import` of a list, such as `(import (System.Text StringBuilder))`,
uses the type's own name, so you can't rename it.

## Workspaces and modules

The server reads every `.lsp` file in the folders you open, except under `bin`, `obj`, `node_modules` and `.git`. It
reads an open file as it is in the editor. A form that doesn't parse gives only its names and parameters.

It follows names between files the way [modules](modules.md) use them: export lists, `require` with `:as`, `:refer` and
`:rename`, re-exports, and `load` of a literal path. A `require` or `load` inside a function or `let` isn't seen by the
rest of the file. One under a condition such as `if` has every branch followed.

A name you import with `:rename` belongs to your file. Renaming it changes your file and the files that import it from
there, but not the module it came from.
