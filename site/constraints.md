# Constraints

An egg packer sells boxes of six. A parameter typed `Integer` accepts `-4` and `7`, but neither is a number of eggs you
can pack. A *constraint* adds a rule to a type. A value is accepted only if it passes the rule.

Some rules are built in. `(Integer :min 6)` accepts an integer that is 6 or more. You write other rules yourself with
`defconstraint`, such as "a multiple of 6".

```lisp
(defconstraint multiple-of "The number has to divide by n."
  :on Integer
  [(n :type Integer)]
  :check (fn [value n] (= 0 (mod value n)))
  :error (fn [value n] (str "has to be a multiple of " n)))

(defn pack [(eggs :type (Integer :multiple-of 6 :min 6))]
  (/ eggs 6))

(pack 12)
;=> 2
(pack 8)
;error> eggs has to be a multiple of 6
```

The name `multiple-of` becomes the keyword `:multiple-of` inside the type. The `6` after the keyword is passed to the
parameter `n`. When `(pack 12)` is called, `:check` receives `12` as `value` and `6` as `n`, and returns `true`.

`(pack 8)` fails the check, and this error is printed:

```text
error: Value not allowed
   ┌─ pack.lsp:10:7
   │
 7 │ (defn pack [(eggs :type (Integer :multiple-of 6 :min 6))]
   │                         ------------------------------- eggs is declared here
   ⋮
10 │ (pack 8)
   │       ^ this is an Integer

pack expects eggs to be:

    (Integer :multiple-of 6 :min 6), which has to be a multiple of 6

But it was given:

    8

Give eggs a value that fits, or change its declared type.
```

The words after "which" are the text that `:error` returned. Lispish adds that text to its own sentence, so write it to
follow "which". Starting with "has to" works well.

## The parts of defconstraint

The name comes first. You can't reuse the name of a [built-in constraint](#built-in-constraints), such as `min`.

The string after the name is optional. Your editor shows it when you hover over `:multiple-of`.

`:on` says which type the constraint can be added to. To allow more than one, write a vector such as `[String List]`.
Using the constraint on any other type is an error.

`[(n :type Integer)]` is the parameter list. It names the values that you write after the keyword. Each parameter is a
name, or a name with a type as in `(n :type Integer)`.

A constraint can take no values. Write `[]` as its parameter list, and put only the keyword after the type. For a
constraint named `even`, that is `(Integer :even)`.

`:check` is a function that returns `true` to accept a value. Its first argument is the value being checked. The rest are
the values from the vector, in the same order.

`:error` takes the same arguments as `:check`. It returns a string that says what the value has to do. The Try It! page
puts the name of the parameter in front of it, as in "eggs has to be a multiple of 6".

## Using constraints

You can add several constraints to one type, and a value has to pass all of them. `pack` rejects `0` because of
`:min 6`, although 0 is a multiple of 6.

The value's type is checked first, then each constraint in the order you wrote them. Checking stops at the first one that
fails, and the error explains that one. `(pack 2)` breaks both rules, and the error says "has to be a multiple of 6".

Write each value after a keyword directly, such as `6` or `"abc"`. You can't use a variable or a calculation there. A
value of the wrong type, such as `(Integer :multiple-of "6")`, is an error.

Define a constraint above the first place you use it.

To share a constraint, [export](modules.md) it from a module like a function. Code that requires the module writes the
module's alias in the keyword:

```lisp no-run
(require "eggs.lsp" :as eggs)

(defn pack [(eggs :type (Integer :eggs/multiple-of 6))]
  (/ eggs 6))
```

## When a value is checked

When the program runs, `:check` is called each time a value is passed to a parameter with that type. Record fields and
`:returns` types are checked in the same way. A value that fails throws the error shown above.

Your editor and `lispish check` can report some mistakes without running the program. This works for a value written
directly in the code, such as `(pack 8)`. A value that has to be calculated, such as `(pack (+ 4 4))`, is only checked
when the program runs.

Your own constraint is only reported early if its `:check` is [pure](effects.md). A pure function computes its result
and does nothing else. If your `:check` prints or changes something, your editor and `lispish check` don't call it, and
you see the error when the program runs.

While you type a constraint, your editor suggests the ones that fit the type. It also shows which values each one takes.

## Only one class, or only what derives from it

A [class](classes.md) as a type takes its own objects and those of every class that derives from it. Two constraints
narrow that. `:exact` takes only the class itself. `:derived` takes only classes that derive from it, at any depth.

```lisp
(defclass Animal)
(defclass Dog (:extends Animal))

(list (matches? (Animal :exact) (new Dog))
      (matches? (Animal :derived) (new Dog)))
;=> (false true)
```

They take no value. You can use them wherever you write a type, such as a parameter, a `deftype` or `(List (Animal :derived))`.

Use them with care. Code that takes only the exact class refuses test doubles and proxies that derive from it.

A type that takes no value, or that a constraint adds nothing to, is an error. For example, no value is exactly an
abstract class, and nothing derives from a sealed class or a record.

Your editor and `lispish check` know that `(new Animal)` is exactly an `Animal`. They report it when you give it where
a `Dog` is wanted, before the program runs:

```lisp no-run
(defclass Animal)
(defclass Dog (:extends Animal))
(defn walk [(dog :type Dog)] :returns String "walking")

(walk (new Animal))   ; reported by lispish check
```

For your own classes, this works for an argument. Write `new` there, or a name that `def` or `let` binds to `new`.
Nothing is reported before the run for what a function returns, or for a value that's only known by its declared class.

A [`match`](pattern-matching.md) on both of them covers the class. Give each a name with `deftype`:

```lisp
(defclass Animal)
(deftype OnlyAnimal (Animal :exact))
(deftype SubAnimal (Animal :derived))

(defn label [(a :type (or Animal String))] :returns String
  (match a
    (OnlyAnimal x) "plain"
    (SubAnimal x) "derived"
    (String s) s))

(label (new Animal))
;=> "plain"
```

## Built-in constraints

Apart from `:exact` and `:derived`, each built-in constraint takes one value.

| Constraint | Accepts | Use it on |
| --- | --- | --- |
| `:min` | a number that is this or more | `Integer`, `Number` |
| `:max` | a number that is this or less | `Integer`, `Number` |
| `:min-length` | at least this many characters or items | `String`, `List`, `Vector`, `Set`, `Map`, `Array`, `Seq` |
| `:max-length` | at most this many characters or items | `String`, `List`, `Vector`, `Set`, `Map`, `Array`, `Seq` |
| `:matches` | text that matches this regular expression | `String` |

`:matches` accepts text when the expression matches any part of it. `"[0-9]+"` accepts `"abc1"`. To test the whole string,
start the expression with `^` and end it with `$`, as in `"^[0-9]+$"`.

The length of a [lazy sequence](lazy.md) isn't checked, because counting its items would mean producing them all.
