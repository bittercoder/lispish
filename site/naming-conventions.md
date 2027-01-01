# Naming conventions

Lispish names are lower case with hyphens, as in `hash-map` and `when-let`, not `HashMap` or `hash_map`. The shape of a
name also says what kind of thing it is. Follow these conventions, so that your names fit in with the built-in ones. In the examples, `(cart :type (List Integer))` declares that `cart` is a list of whole numbers.

```lisp
(defn add-item [(cart :type (List Integer)) item] (cons item cart))
(defn cart-total [(cart :type (List Integer))] (apply + cart))

(cart-total (add-item (add-item '() 5) 7))
;=> 12
```

When you call .NET, keep the .NET spelling, as in `Task:Delay` and `.Message`.

## Verbs and nouns

A name that does something is a verb. A name that makes or holds something is a noun.

| Kind | Written as | Examples |
| --- | --- | --- |
| Function that does something | a verb | `reverse`, `join`, `println`, `spawn` |
| Function that makes a value | the noun it makes | `vector`, `pair`, `hash-map`, `atom` |
| Function that gets a part of a value | a noun | `first`, `keys`, `pair-first` |
| Value | a noun | `price`, `total`, `*args*` |

Reading a name in a sentence helps. `(add-item cart item)` says "add an item to the cart", and `cart-total` names the
total of a cart.

Write `*name*` for special values only, such as `*args*`. Use one word for one idea: if one function says `remove`,
another shouldn't say `delete`. `(names)` lists what's already defined.

## Families of names

When several names are about one kind of thing, start each with that thing. They then sit together when an editor lists
or completes them.

```lisp
(defn cart-total [(cart :type (List Integer))] (apply + cart))
(defn cart-count [(cart :type (List Integer))] (count cart))
(defn cart-empty? [(cart :type (List Integer))] (empty? cart))

(cart-count '(5 7))
;=> 2
```

The built-in `group-join`, `group-leave` and `group-send` work this way.

Put the verb first, as in `add-item`, for a single operation whose arguments make plain what it acts on. Don't mix the
two shapes in one family.

When there are many names, or some are private to one file, group them in a [module](modules.md) instead of using a
prefix. Don't start a module's name with `lispish.`, which is reserved for [built-in modules](loading.md#built-in-modules).

## Endings

| Ending | Means | Examples |
| --- | --- | --- |
| `?` | a predicate: it returns `true` or `false` | `empty?`, `even?`, `has?` |
| `!` | it changes something that exists | `set!`, `swap!`, `reset!`, `put!` |
| `-async` | it defines, or is, something that awaits | `defn-async`, `delay-async` |

A `?` name returns only `true` or `false`. If your function returns the thing it found, don't end it in `?`: name it
`find-` something. The built-in `some` has no `?` because it returns the first true value its function gives.

A `!` tells the reader to look for what changed, such as an atom, a mutable dictionary or a field. `(sort items)`
returns a new sequence and leaves `items` alone, so it has no `!`.

```lisp
(defn adult? [age] (>= age 18))
(def counter (atom 0))

(swap! counter inc)
;=> 1
(adult? 20)
;=> true
```

`-async` goes after the verb. A function that returns a task without awaiting it is an ordinary function, so name it
for what it returns, as in `fetch-task`. An adjective goes before a noun, as in `mutable-dict`.

## Defining forms

A form that defines a kind of thing is `def` and the kind, with no hyphen: `defclass`, `defrecord`, `defunion`,
`defmacro`, `defserver`. Name your own the same way, as in `defwidget`.

A form that tests a value and binds it to a name starts with the test: `if-let`, `when-let`.

```lisp
(defn find-user [id] (if (= id 1) "Ada" nil))

(when-let [user (find-user 1)]
  user)
;=> "Ada"
```

## Private helpers

Start the name of a helper that callers shouldn't use with `%`. Lispish's own helpers, such as `%match-test`, are
written this way. `(names)` and completion leave such names out.

You can still call a `%` name, which a macro's expansion may need to do. In a module, leave a private helper out of the
export list instead.

```lisp
(defn %double [(n :type Integer)] (* 2 n))
(defn quadruple [(n :type Integer)] (%double (%double n)))

(quadruple 3)
;=> 12
```
