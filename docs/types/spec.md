# The type system: what it promises and its rules

This is the reference for people and agents who change Lispish's type system. It says what has to be true, so that a
difference between it and the code is a bug in one of them. [The Types chapter](../../site/types.md) teaches the
language, [the ADRs](../adr) say why it is this way, and [the glossary](../../GLOSSARY.md) defines the terms.

**Draft.** It covers meaning, promises and narrowing. The relation between types, the typing of each form and the
coverage of `match` are still to be written.

## How to read it

Each promise and rule has an ID, which tests and commits can name. Each has a status:

| Status | Meaning |
|---|---|
| holds | No counterexample is known. This is evidence from tests, not a proof |
| gap | A counterexample is known, and the code should change |
| undecided | The code does something, but nobody has decided that it's right |

An *exception* is a case that the promise leaves out on purpose. Every counterexample here was run against `9ef5d919`.

`v` is a value, `e` is code, and `A`, `B`, `T` and `Q` are types.

## Meaning

**M1. Fits.** A type means the set of values that the running program accepts for it. `v` *fits* `T` when
`Admit.Accepts` says so, with any tests in `T` run. Every other rule is defined from this one. Some results that may
surprise you:

| Type | Values that fit |
|---|---|
| `Any` | Every value, `nil` included |
| `Object` | Every value except `nil` |
| `Nothing` | None |
| `Double`, `Ratio` | Integers too: `1` fits both. `1.0` doesn't fit `Integer` |
| A .NET type | Any value that converts to it, so `:Monday` fits `System.DayOfWeek` |
| `(suggest ...)` | Every value |
| `{:k T}` | Any map whose `:k` fits `T`. Other keys are allowed |
| `(fn [A] B)` | Anything that can be called. What it takes and returns isn't looked at |
| `(LazySeq T)`, and `(Seq T)` for a lazy sequence | Any lazy sequence. Its items aren't looked at |
| A type variable with no constraint | Every value |

Whether a value fits can change. An atom, a mutable dictionary or a `where` test can give another answer later.

**M2. The relation.** `Relations.Relate(A, B)` says how the values of `A` stand to `B`:

| Answer | Requires |
|---|---|
| Yes | Every value that fits `A` fits `B` |
| No | No value that fits `A` fits `B` |
| Maybe | Nothing. It is always a correct answer, though a less useful one |

If no value fits `A`, the answer is Yes. A Maybe carries a reason, and the reason decides what is reported (M4).
Status: holds. Test: `RelateAgreesWithAdmission`.

**M3. Inferred types.** Checking before running gives each piece of code a type or *unknown*. Unknown makes no claim.
`Any` is a claim that is always true, and the checker reports as little about it as about unknown.

**M4. What is reported.** The relation gives the same answer in every mode. The mode only picks which answers to
report, in `Policy`. This table is about the parameters and results of Lispish functions. The checker doesn't compare a
declared type with the parameter of an ordinary .NET method, in either mode (P3-f):

| Answer for a value given where `B` is wanted | Loose | Strict |
|---|---|---|
| No | reported | reported |
| Maybe, as the items can never fit, so only an empty collection or a lazy sequence gets through | reported | reported |
| Maybe, as the value may be `nil` | | reported |
| Maybe, as some members of a *declared* `(or ...)` don't fit | | reported |
| Maybe, as some members of an *inferred* `(or ...)` don't fit | | |
| Maybe, as a `Pid` doesn't say which server it runs | | reported |
| Maybe, for any other reason: a narrower number, a `where` test, a key that may be missing, a broader type | | |
| The type is unknown, for an argument | | reported, except as in P3-h and P3-i |
| The type is unknown, for a declared result | | (P3-g) |

## Promises

These are about every program, not only the ones in the tests.

**P1. Truth.** If the checker infers `T` for `e`, and running `e` gives `v`, then `v` fits `T` at that moment.

- Assumes that the types stated for built-in functions are right, as nothing checks them. A `LispishType` attribute on a
  C# method is checked when the method returns, but not for a method that returns a task, or for `out` and `ref`
  parameters.
- Status: gap. See N2, N4, N6, N7 and N9, and the two below.
- The run never checks a result declared as a type variable. The checker reports one that plainly isn't of the variable's
  type, such as a literal, but misses others, such as an `Any`. This is strict-clean and fails:

  ```lisp
  (defn pick<A> [(a :type A) (b :type Any)] :returns A (if true b a))
  (defn number [(n :type Integer)] :returns Integer 1)
  (number (pick 1 "x"))
  ```

- A type argument of something mutable can stop being true when the same object is
  changed through a broader type. This is also strict-clean and fails:

  ```lisp
  (defn number [(n :type Integer)] :returns Integer 1)
  (defn put [(a :type Atom)] :returns Any (reset! a "x"))
  (defn f [(a :type (Atom Integer))] :returns Integer (put a) (number (deref a)))
  (f (atom 1))
  ```

**P2. No false alarms.** If loose mode reports that a value doesn't fit, running that code always raises an error.
From [ADR 0002](../adr/0002-types-are-optional-and-checked-as-the-program-runs.md).

- Code that never runs can be reported. The promise is about what happens if it does run.
- Exception P2-a: collections whose items can never fit are reported, although an empty one would be accepted. Giving a
  `(List String)` to a `(List Integer)` parameter is an example. A lazy sequence is reported too, although it's accepted
  whatever it holds, and fails only when an item is used. ADR 0002 doesn't mention this exception.
- Status: gap, as P1's failures in N2, N4, N6, N7 and N9 each cause a false alarm in loose mode.

**P3. Strict-clean means something.** If strict mode reports nothing, running the program never gives a declared
parameter or result a value that doesn't fit, apart from these exceptions:

| ID | Not reported | On the [strict mode page](../../site/strict-mode.md)? |
|---|---|---|
| P3-a | A number given where a narrower one is wanted, such as a `Double` for an `Integer` | Only `Int32` and ratios |
| P3-b | A member of an inferred `(or ...)` that doesn't fit | Yes |
| P3-c | A value that fails a `where` test | No |
| P3-d | A key that may be missing: `Optional` in the type given, not mentioned by it, or the type given is a plain `Map` | No |
| P3-e | Any other broader type, such as `Object` for a `String`, `(Seq Integer)` for a `(List Integer)`, or `Keyword` for an enum | No |
| P3-f | An argument of a .NET call, even one that can never fit | Only unknown values |
| P3-g | A value of unknown type, returned where `:returns` declares a type | No |
| P3-h | An argument of unknown type for a `fn` or `Function` parameter | No |
| P3-i | What `(expect Any x)` gives | No |

- Status: gap. P1's failures get past strict mode too, and so does N8.
- P3-c, P3-d, P3-e, P3-g and P3-h are undecided: nothing records that they were left out on purpose. P3-g matters most, as
  it lets the simplest mistake through. This is strict-clean and fails:

  ```lisp
  (defn g [x] :returns Integer x)
  (g "a")
  ```

**P4. No silence.** Every piece of code has a type, or is unknown for a reason that the checker can give.

- Status: gap. Inference returns null for unknown, so a form with no rule looks the same as one that can't be known.

**P5. Modes only change reports.** A program runs the same in strict and loose mode. From
[ADR 0003](../adr/0003-strict-mode-only-changes-what-is-reported.md). Status: holds.

**P6. Declared types are enforced.** A value has to fit the declared type of a parameter or result at the moment it's
given: at every call, every return and every `set!`. From ADR 0002.

- It can stop fitting later, if it's something mutable.
- As M1 says, this enforces little for a `fn` type or a type variable. The items of a lazy sequence are checked when
  they're used.
- Status: holds.

**P7. Checking runs nothing unsafe.** An editor runs code from a program only if Lispish can tell that it's pure. From
[ADR 0006](../adr/0006-editors-run-only-what-lispish-knows-is-pure.md).

- Exception P7-a: if the person lists a package in their own `lispish.types.trustedPackages` setting, the editor believes
  what that package declares to be pure.
- Status: holds.

## Narrowing

Narrowing gives a name a more exact type in code that runs only if a test passed or failed. The code is in
`Inference.Narrowing.cs` and `Inference.Control.cs`.

### What makes a narrowing correct

**N1. Keep everything possible.** Say `x` has type `T`, and a test asks whether `x` fits `Q`. Let `R` be the type after
the test:

```text
passed    every v that fits T and fits Q           must fit R
failed    every v that fits T and doesn't fit Q    must fit R
```

`R` may be broader than it needs to be. It must never leave a possible value out.

For `T = (or M1 M2 ...)`, this decides when a member may be dropped:

```text
passed    drop M only if Relate(M, Q) is No
failed    drop M only if Relate(M, Q) is Yes
```

**N2. The passed branch drops too much.** The code drops every member whose answer isn't Yes, so it also drops those
with Maybe. Status: gap. The failed branch follows N1.

```lisp
(defn text [(s :type String)] :returns Integer 1)
(defn f [(x :type (or (List Integer) (Seq String)))] :returns Integer
  (if (list? x) (text (first x)) 0))
(f (list "a"))   ; runs, but both modes report that (first x) is (or Integer nil)
```

The list `("a")` fits `(Seq String)`, and it's a list, but `(Seq String)` was dropped. `(or Int32 Ratio)` tested with
`(matches? Integer x)` goes wrong in the same way: `3000000000` fits `Ratio` and not `Int32`.

### What each test says

`x` is a name. `k` is `(:key x)` or `(get x :key)`.

| ID | Test | Passed | Failed | Status |
|---|---|---|---|---|
| N3 | `(some? x)`, `(some? k)` | not `nil` | `nil` | holds |
| | `(nil? x)`, `(nil? k)`, and `(= x nil)`, `(= k nil)` | `nil` | not `nil` | holds |
| N4 | `(matches? Q x)` | fits `Q` | doesn't fit `Q` | gap: N2, N7 |
| | a built-in predicate, such as `(string? x)` | fits its type | doesn't | gap: N2 |
| | `(Order? x)`, for a record or a case | is an `Order` | isn't | gap: N6 |
| | `(= x literal)` | can equal the literal | isn't that literal | gap: see below |
| | `(has? x :key)` | `(:key x)` is there | nothing | holds |
| N5 | `(not t)` | what `t` says if it failed | what `t` says if it passed | holds |
| | `(and t u)` | both | what `t` and `u` both say on failing, as an `or` | holds |
| | `(or t u)` | what both say on passing, as an `or` | both failed | holds |
| | `(f x)`, where `f` is one function of one parameter and its body is one test | what the body says | the same | holds |
| | anything else | nothing | nothing | |

`/=`, `!=` and `not=` are `=` with the columns swapped. Numbers of different types can be equal, so `(= x 1)` has to keep a
`Double`, and does. It goes wrong for a `one-of`: with `x` an `(or (one-of 1 2) Symbol)`, `(= x 1.0)` drops the `one-of`,
so both modes report that `x` is a `Symbol` in code that runs. For a value of unknown type, `symbol?` says nothing, and `list?` says only that it's a sequence.

Tests: `A_test_narrows_what_it_tests`, `A_test_says_something_in_both_branches`, `What_is_left_is_judged`.

**N6. The test must be the one it looks like.** A name like `Order?` narrows only if it is the predicate that
`defrecord` or `defunion` made. Status: gap. The code goes by the name, so a program's own `Order?` narrows too:

```lisp
(defrecord Order [(id :type Integer)])
(defn Order? [x] :returns Boolean true)
(defn text [(s :type String)] :returns Integer 1)
(defn f [(x :type (or Order String))] :returns Integer
  (if (Order? x) (text x) 0))
(f "a")   ; runs, but both modes report that x is an Order
```

**N7. A narrowing ends when the value can change.** It lasts only while nothing can have changed what was tested.
Status: gap. Known ways it goes wrong:

- What a mutable dictionary holds is still narrowed after a write to it:

  ```lisp
  (defn text [(s :type String)] :returns Integer 1)
  (defn f [(d :type (MutableDictionary Keyword String))] :returns Integer
    (if (nil? (get d :k)) (do (put! d :k "a") (text (get d :k))) 0))
  (f (mutable-dict))   ; runs, but both modes report that (get d :k) is nil
  ```

- `(matches? (Atom Integer) a)` still narrows `a` after a `reset!` puts a `String` in it, if the `reset!` is in a function
  that takes any `Atom`. The same is likely for anything mutable that `matches?` looks inside.
- `(matches? (LazySeq Integer) s)` passes without looking at the items (M1), and nothing checks them later. The checker
  still takes the items to be `Integer`. Undecided: `matches?` could say only `LazySeq`, or could return a sequence that
  checks its items.

**N8. A name that `set!` changes isn't narrowed.** Status: gap, as the code does more than this. It goes by spelling
across the whole file, and it stops judging the name as well as narrowing it. One `set!` of any `x` hides mistakes with
every other `x`:

```lisp
(defn text [(s :type String)] :returns Integer 1)
(defn g [] :returns Integer (let [x 1] (set! x 2) 3))
(defn f [(x :type (or String nil))] :returns Integer (text x))
(f nil)   ; fails, and strict mode reports nothing. Without g, it reports that x may be nil
```

### Where a narrowing applies

**N9.** A test narrows the code that runs only after that test gave that answer:

| Form | Narrowed code |
|---|---|
| `(if t a b)` | `a` if passed, `b` if failed |
| `(when t body...)`, `(unless t body...)` | the body, if passed or failed |
| `(and t u ...)`, `(or t u ...)` | each later part, if passed for `and` or failed for `or` |
| `(cond t a u b ...)` | `a` if passed, and everything after it if failed |
| `(match x p :when g a ...)` | see N10 |
| `(check-arg x t "...")` | everything after it in the same body, if passed |
| `(when t ... (throw e))`, and `unless` and `if` that end in `throw` or `raise-error` | everything after it in the same body, or after it in the file at the top level |
| A `:when` in `for` | the later bindings and the body, if passed |

A narrowing follows the binding and not the spelling, so an inner `x` isn't narrowed by a test of an outer one. Status:
holds, apart from the top level, which is a gap: defining a name again doesn't end its narrowing. Both modes report the
last line here, which runs:

```lisp
(defn text [(s :type String)] :returns Integer 1)
(defn env [] :returns (or String nil) nil)
(def y (env))
(unless (nil? y) (raise-error "no"))
(def y "a")
(text y)
```

Tests: `The_name_has_no_type_elsewhere`, `A_guard_at_the_top_level_that_throws_narrows_what_follows`.

**N10. `match` on a name.** In the result of a clause, `x` is narrowed by that clause's pattern and guard, and by every
earlier clause that didn't match:

| Pattern | `x` in this clause | `x` in later clauses |
|---|---|---|
| A record or case, such as `(circle r)` | is a `circle` | isn't, if every field is a plain name and there is no guard |
| `nil` or a literal | nothing | isn't that value, if there is no guard |
| Any pattern with `:when g` | what `g` says on passing | nothing |
| A type pattern, such as `(String s)` | nothing (N11) | nothing (N11) |

Status: holds.

### What isn't narrowed

These are safe, as they only make the checker know less. Each can make strict mode report code that is right.

**N11. Undecided.** Nothing says whether these should narrow:

- `x` after a type pattern: `(match x (String s) (text x) _ (number x))`. `s` does get its type. The message for this
  mistake suggests `match`, so it's the one most likely to matter.
- What a key holds, by a type test: `(string? (:v p))` or `(matches? String (:v p))`. `some?` and `nil?` do work on a key.
- `x` after a call to a function that is declared `:returns Nothing`, or after a `cond` with a clause that throws.
- A test that was given a name: `(let [ok (some? x)] (if ok ...))`.
- Another name for the same value: `(let [y x] (if (some? x) (text y) 0))`.
- `x` in `(case x ...)`, and two names compared with `=`.
