# Naming conventions

Lispish names are written in lower case with hyphens, as in `string-length` and `when-let`, not `StringLength` or
`string_length`. The name's shape also says what kind of thing it is. This page lists those shapes, so that the names
you write fit in with the ones Lispish has.

## Verbs for what does, nouns for what is

A name that does something is a verb. A name that gives or holds something is a noun.

| Kind | Written as | Examples |
| --- | --- | --- |
| Function or form that does something | a verb | `define`, `spawn`, `reverse`, `join`, `println` |
| Function that makes a value | the noun it makes | `vector`, `pair`, `hash-map`, `atom` |
| Function that gets a part of a value | a noun, or the noun then the part | `first`, `second`, `pair-first`, `keys` |
| Value | a noun | `price`, `total`, `*args*` |

So `(reverse items)` is something you do, and `items` or `total` is something you have. When you can't tell which a name
is, read it as a sentence: `(add-item cart item)` says "add an item to the cart", and `cart-total` names the total of a
cart. Don't give a value a verb's name, as in `calculate`, or a function a bare noun's name, unless it makes that noun,
as `vector` does.

```lisp
(define (add-item cart item) (cons item cart))
(define (cart-total cart) (apply + cart))

(let (cart (add-item (add-item '() 5) 7))
  (cart-total cart))
;=> 12
```

## Noun first, to group a family

Where several names belong together, start each with the thing they are about, then say what is done or asked. Names
that start alike sit together when they are listed and completed in an editor.

```lisp
(define (cart-total cart) (apply + cart))
(define (cart-count cart) (count cart))
(define (cart-empty? cart) (empty? cart))

(cart-count '(5 7))
;=> 2
```

Lispish does this where a family is small and its members are all about one kind of thing: `group-join`, `group-leave`
and `group-send` are about process groups, and `process-info` and `process-mailbox` are about a process. A family that
works on a record or union follows it too, with the type, then the field: `pair-first`, `dotnet-member-kind`.

Use verb first, as `add-item` does, for a single operation that acts on a thing that is plain from its arguments. The
two shapes don't mix within a family: if you start `cart-total` and `cart-count`, don't add `add-to-cart`.

## Endings that say what a name does

| Ending | Means | Examples |
| --- | --- | --- |
| `?` | a predicate: it answers true or false | `empty?`, `list?`, `even?`, `has?` |
| `!` | it changes something that exists, as well as giving a value | `set!`, `swap!`, `reset!`, `add!`, `put!` |
| `-async` | it awaits, so it is used in an async function | `define-async`, `delay-async` |

A `?` name always gives `true` or `false`, and nothing else. It is a question about its argument, so it is named as one
(`adult?`, not `check-adult?`). `some` has no `?` because it gives the first true result of its function, not `true`.
`nil?` is true only of `nil`, and `empty?` is the test for an empty sequence or `nil`.

A `!` name changes something that is already there, such as an atom, a mutable dictionary or a field. A function that
makes a new value and leaves the old one alone has no `!`. `(sort items)` gives a new sorted sequence, so it does not
have one. `set!` assigns a name, field or indexer, `put!` puts a value in a mutable dictionary, and `add!` and `remove!`
change a .NET event. `set` is a noun, which makes an immutable set.

```lisp
(define (adult? age) (>= age 18))

(define counter (atom 0))
(swap! counter inc)
(adult? 20)
;=> true
```

`-async` goes at the end, after the verb: it modifies an action, as it does in `define-async` and `delay-async`. A name
that makes something and describes it with an adjective puts the adjective first, as `async-lambda` and `mutable-dict`
do: they are an async lambda and a mutable dictionary. The rule is that the verb or the noun comes first, and what
qualifies it follows a verb or precedes a noun.

```lisp
(define-async (fetch-total)
  (delay-async 10)
  42)

(await (fetch-total))
;=> 42
```

## Names that define things

`define` and `define-async` define a function or a value. A form that defines something of a kind, such as a class, record
or union, is `def` and the kind, with no hyphen: `defclass`, `defrecord`, `defunion`, `defmacro`, `defserver`. When you
write a macro that defines something of a kind of your own, name it the same way, as `defwidget`, and keep `define-` for
macros that are `define` with a changed behaviour.

Forms that test and then act put the test first: `if-let`, `when-let`. Write `(when-let (user (find-user id)) ...)`.

## Applying these to your own code

1. **Name functions for what they do, and values for what they are.** `(parse-order text)` and `order`.
2. **End a predicate with `?`, and make it return `true` or `false`.** If you find yourself returning the thing found, that
   is a lookup, so name it `find-` something.
3. **End a name with `!` only when it changes something that is already there.** A reader seeing `!` knows to look for
   what changed.
4. **Use `-async` for forms that await, as Lispish does.** A function that returns a task without awaiting it is not
   `-async`: it is an ordinary function that returns a task, and the name should say what it gives, as `fetch-task` does.
5. **Start the names of a family with the same noun** and keep them in one order: `cart-total`, `cart-count`,
   `cart-empty?`.
6. **Use `*name*` for values that are special**, as `*args*` is, and nowhere else.
7. **Use the same word for the same idea.** If one function says `remove`, another shouldn't say `delete` for the same
   thing. Call `(names)` to list what is already defined before choosing a word.
8. **Let a [module](modules.md) do the grouping, rather than a prefix,** when the names are many or are private to one
   file, and export only what callers use.
9. **Start a helper that is not for callers with `%`.** Lispish's own helpers, such as `%match-test`, are written this
   way. `(names)` and completion leave them out, but they can still be called, which a macro's expansion needs. In a
   module, leave a private helper out of the export list instead.
10. **Say once what a thing is, and use that word.** Immutable maps are `hash-map` and mutable ones are `mutable-dict`,
   and `get` and `has?` work on both. There is no `map-get` to learn.

When you write .NET interop, the .NET names stay as .NET writes them: `Task:Delay` and `.Message` are in
PascalCase because they are .NET members. Your own Lispish names around them are lower case with hyphens.
