# The type system: what it promises and its rules

This is the reference for people and agents who change Lispish's type system. It says what has to be true, so that a
difference between it and the code is a bug in one of them. [The Types chapter](../../site/types.md) teaches the
language, [the ADRs](../adr) say why it is this way, and [the glossary](../../GLOSSARY.md) defines the terms.

It covers what types mean, what the system promises, how two types compare, the type of each form, narrowing, and
`match`. Data frames, `flow`, servers and computed types aren't covered yet.

## How to read it

Each promise and rule has an ID, which tests and commits can name. Each has a status:

| Status | Meaning |
|---|---|
| holds | No counterexample is known. This is evidence from tests, not a proof |
| gap | A counterexample is known, and the code should change |
| undecided | The code does something, but nobody has decided that it's right |

The spec says what should happen, even where the code doesn't do it yet. An *exception* is a case that a promise leaves
out on purpose, so it's correct behaviour.

`TypeSpecTests` runs the examples. The word after `lisp` on a code block says what has to happen today:

| Word | Meaning |
|---|---|
| `missed` | Strict mode reports no error, and the program fails |
| `false-alarm` | Loose mode reports an error, and the program runs |
| `reported` | Strict mode reports an error |
| `clean` | Strict mode reports no error, and the program runs |

### Changing it

- **Closing a gap.** In the same change, remove the gap's text from here, including where other rules mention it, and set
  the status to `holds`. Change its example to `reported` or `clean` if it still helps to explain the rule, and delete it
  if not. The test fails until you do.
- **Finding a gap.** Add it to the rule it breaks, with the smallest example.
- **Deciding something undecided.** Write the rule, and make it an exception, a gap or `holds`.

## Notation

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
| `Double`, `Single`, `Decimal` | Only a value of that type. `1` doesn't fit `Double`, so the caller writes `1.0` or `(double n)` |
| `Ratio` | Integers too, as `(/ 4 2)` is `2`. `1.0` doesn't fit `Integer` |
| A .NET type | A value of that type, or of one that derives from it or implements it. The exceptions are M1-a to M1-d |
| `(suggest ...)` | Every value |
| `{:k T}` | Any map whose `:k` fits `T`. Other keys are allowed |
| `(fn [A] B)` | Anything that can be called. What it takes and returns isn't looked at |
| `(LazySeq T)`, and `(Seq T)` for a lazy sequence | Any lazy sequence. Its items aren't looked at |
| A type variable with no constraint | Every value |

The body of a function gets the value that was passed, and it's never converted. A `Double` that is an integer would do
integer arithmetic, so `(/ 1 3)` would give a ratio. What's given to .NET is converted, as .NET does it: an argument of a
.NET method, the result of a class's own method, and what is put in a property or a `Dictionary<string,double>`.

```lisp reported
(defn area [(w :type Double) (h :type Double)] :returns Double (/ w h))
(area 1 3)
```

- Exception M1-a: a keyword given for a .NET enum becomes the enum's value, also where the enum is one choice of an
  `(or ...)`. It stays a keyword if another choice takes it as it is.
- Exception M1-b: an integer fits a sized integer type, such as `Int32`, if it's in the type's range. It also fits
  `System.Numerics.BigInteger`. A character fits `System.Text.Rune`.
- Exception M1-c: a function fits a delegate type, such as `System.Func<Int32,Int32>`, if the delegate can call it. The
  body gets the function.
- Exception M1-d: a collection fits a read-only collection interface, such as `IReadOnlyList<Int32>`, if its items fit.
  A map fits the dictionary ones. The body gets the collection. A .NET union type takes what one of its cases takes.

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
declared type with the parameter of an ordinary .NET method, in either mode (P3-b), apart from the members of a typed
dictionary:

| Answer for a value given where `B` is wanted | Loose | Strict |
|---|---|---|
| No | reported | reported |
| Maybe, as the items can never fit, so only an empty collection or a lazy sequence gets through | reported | reported |
| Maybe, as a function takes or gives a type that can never fit, or takes another number of parameters | reported | reported |
| Maybe, as the value may be `nil` | | reported |
| Maybe, as some members of a *declared* `(or ...)` don't fit | | reported |
| Maybe, as some members of an *inferred* `(or ...)` don't fit | | |
| Maybe, as a union is given where one of its cases is wanted | | reported |
| Maybe, as a `Pid` doesn't say which server it runs | | reported |
| Maybe, for any other reason: a narrower number, a `where` test, a key that may be missing, a broader type | | |
| The type is unknown, for an argument | | reported, except as in P3-c and P3-h |
| The type is unknown, for a declared result | | reported. Gap: see P3 |

## Promises

These are about every program, not only the ones in the tests.

**P1. Truth.** If the checker infers `T` for `e`, and running `e` gives `v`, then `v` fits `T` at that moment.

- Assumes that the types stated for built-in functions are right, as nothing checks them. A `LispishType` attribute on a
  C# method is checked when the method returns, but not for a method that returns a task, or for `out` and `ref`
  parameters.
- Status: gap. See F2, F3, F4, F6, N2, N4, N6, N7 and N9, and the two below.
- The run never checks a result declared as a type variable. The checker reports one that plainly isn't of the variable's
  type, such as a literal, but misses others, such as an `Any`. This is strict-clean and fails:

  ```lisp missed
  (defn pick<A> [(a :type A) (b :type Any)] :returns A (if true b a))
  (defn number [(n :type Integer)] :returns Integer 1)
  (number (pick 1 "x"))
  ```

- A type argument of something mutable can stop being true when the same object is
  changed through a broader type. This is also strict-clean and fails:

  ```lisp missed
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
- Status: gap. Every gap in P1 can cause a false alarm in loose mode, as a value is then judged by a type that it isn't of.

Undecided. These are reported in both modes although the code runs, and ADR 0002 mentions neither. Each finds likely
mistakes, so the answer may be to make them exceptions:

| ID | Reported | Why it runs |
|---|---|---|
| P2-b | A function given for `(fn [A] B)`, if what it takes or gives can never fit, or it takes another number of parameters | The run accepts any function (M1) |
| P2-c | A value of the wrong type put in a typed atom or mutable dictionary, with `reset!`, `put!` or `.Add`, or looked up in one with `.ContainsKey` | The run checks the container when it's given, and not what is put in it later |

```lisp false-alarm
(defn name-of [(n :type Integer)] :returns String "a")
(defn show [(g :type (fn [Integer] Integer))] :returns String (str (g 1)))
(show name-of)
```

```lisp false-alarm
(defn f [(a :type (Atom Integer))] :returns Any (reset! a "x"))
(f (atom 1))
```

**P3. Strict-clean means something.** If strict mode reports nothing, running the program never gives a declared
parameter or result a value that doesn't fit.

Exceptions, which strict mode doesn't report on purpose:

| ID | Not reported | Why |
|---|---|---|
| P3-a | A value that fails a `where` test | Only running the test can tell |
| P3-b | An argument of a .NET call, even one that can never fit, apart from the members of a typed dictionary | .NET picks the overload and converts as the program runs |
| P3-c | What `(expect Any x)` gives | The program has said that it takes anything |

Status: gap. The gaps in P1 and N8 get past strict mode, and so do these:

- Strict mode has to report a value of unknown type that is returned where `:returns` declares a type, as it does for an
  argument. It doesn't:

  ```lisp missed
  (defn g [x] :returns Integer x)
  (g "a")
  ```

- A call written directly in `try`, `catch` or `doto` isn't judged, in either mode. Inside a `let` or `do` there, it is:

  ```lisp missed
  (defn text [(s :type String)] :returns Integer 1)
  (defn f [] :returns Integer (try (text 1) (finally (println "done"))))
  (f)
  ```

- A declared `(or ...)` is asked about when it's a parameter or a field, but not when it's an item that `first` gives:

  ```lisp missed
  (defn number [(n :type Integer)] :returns Integer 1)
  (defn f [(v :type (Vector (or Integer String)))] :returns Integer (number (?? (first v) 1)))
  (f ["a"])
  ```

Undecided. None of these is reported, and nothing records whether that's on purpose:

| ID | Not reported | On the [strict mode page](../../site/strict-mode.md)? |
|---|---|---|
| P3-d | A number given where a narrower one is wanted, such as a `Number` for an `Integer` | Only `Int32` and ratios |
| P3-e | A member of an inferred `(or ...)` that doesn't fit, as in `(if ready 1 "a")` | Yes |
| P3-f | A key that may be missing: `Optional` in the type given, not mentioned by it, or the type given is a plain `Map` | No |
| P3-g | Any other broader type, apart from a union for one of its cases, such as `Object` for a `String`, `(Seq Integer)` for a `(List Integer)`, or `Keyword` for an enum | No |
| P3-h | An argument of unknown type for a `fn`, `Function` or `Object` parameter. `Object` refuses `nil` | No |
| P3-i | What a function is given when it's called by another, as in `(apply number (list "a"))`, `(map number x)` with a plain `List`, or a `Function` parameter | No |

**P4. No silence.** Every piece of code has a type, or is unknown for a reason that the checker can give.

- Status: gap. Inference returns null for unknown, so a form with no rule looks the same as one that can't be known. F5
  lists the forms known to have no rule.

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

## The relation between types

How `Relate(A, B)` is worked out, in `Relations.cs`. M2 says when each answer is correct. These rules say which answer to
expect, as a Maybe is always correct but may hide a mistake.

**R1.** Yes, if the types are equal, `B` takes every value, or no value fits `A`. No, if no kind of value can be of both,
such as a `List` and a `Vector`, a record and a shape, or an `Integer` and a `System.Uri`. The rest is for types that share
a kind of value.

**R2. Choices.**

| | Yes | No | Otherwise |
|---|---|---|---|
| `A` is `(or ...)` | every member is Yes | every member is No | Maybe |
| `B` is `(or ...)` | some member is Yes | every member is No | Maybe |
| `A` is `(and ...)` | some part is Yes | some part is No | Maybe |
| `B` is `(and ...)` | every part is Yes | some part is No | Maybe |
| `A` is `(one-of ...)` | every value fits `B` | no value fits `B` | Maybe |

**R3. Bounds and tests.** If `A` has a bound or a `where` test, it's judged as the type it narrows. If `B` has one, the
answer is No when the type it narrows is No, and Maybe otherwise.

**R4. Numbers.** A narrower number is Yes for a broader one, such as `Byte` for `Int32`, and every number type for `Number`.
The other way is Maybe. `Double`, `Single` and `Decimal` are No for every number type but themselves and `Number`, and so
is the other way.

**R5. Collections.** `(List A)` for `(List B)` is judged by its items, and so are the other collections, the keys and
values of a `Map`, and any sequence for a `Seq`. If the items are No, the answer is Maybe with the reason that only an
empty collection fits, which is reported as a No is (M4, P2-a).

- A queue has to match exactly, so a `(stm/Queue Integer)` is No for a `(stm/Queue Number)`. From
  [ADR 0012](../adr/0012-a-queue-keeps-the-type-it-was-made-with.md).
- An atom, a tref and a mutable dictionary are judged by their items, so an `(Atom Integer)` is Yes for
  `(Atom (or Integer String))`. That's true when it's asked, but the function that takes it may put a `String` in.
  Status: gap. They have to match exactly, as a queue does. Matching alone doesn't close P1's gap, as a plain `Atom` or an
  untyped parameter can still be written to. A queue is safe because it keeps its type and checks each `put!`.

**R6. Tuples.** No if the lengths differ or any place is No. Yes if every place is Yes.

**R7. Records and unions.** A record is Yes for itself and No for any other, including one of the same name from another
module. A case is Yes for its union, a union is Maybe for one of its cases, and two cases are No. Type arguments are
compared in the direction that the union's fields use them: the same way, the opposite way for what a function field
takes, and both ways where a field can be written to.

**R8. Shapes.** `B`'s keys are judged one by one, and keys that only `A` has are ignored.

| `A`'s key | Answer |
|---|---|
| Has a type that is No for `B`'s | No, unless the key is `Optional` in both |
| Is `Optional`, and `B` requires it | Maybe |
| Isn't mentioned, and `A` is a `(Map K V)` | No, if the key is required and `K` can't be a keyword or `V` is No for `B`'s type. Maybe otherwise |
| Isn't mentioned, and `A` is a shape or a plain `Map` | Maybe, as the map may still have it. Yes, if it's `Optional` in `B` with the type `Any` |

**R9. Functions.** `(fn [A] B)` is Yes for `(fn [C] D)` if they take the same number of parameters, `C` is Yes for `A`, and
`B` is Yes for `D`. Otherwise it's Maybe and never No, as the run accepts any function (M1). Some of these are still
reported (P2-b).

**R10. .NET types.** Yes if .NET can assign one to the other. No if both are sealed and neither can be assigned to the other.
Otherwise Maybe, as a subclass or an interface could fit both.

Status of R1 to R10: holds, apart from what R5 leaves undecided. Tests: `RelateTests`, `TypeIdentityTests`,
`TypeRelationPropertyTests`.

## The type of each form

**F1.** What the checker infers for common code. The names are defined by:

```lisp clean
(defrecord Order [(id :type Integer) note])
(defunion Shape (circle (r :type Integer)) (dot))
(deftype Person {:name String :nick (Optional String)})
(defn plain [(x :type Integer)] x)
(defn stated [(x :type Integer)] :returns String "a")
(defn-async later [] :returns Integer 1)
(def (ready :type Boolean) true)
(def (maybe :type (or String nil)) "a")
(def (d :type Double) 1.5)
(def (xs :type (List Integer)) (list 1))
(def (names :type (Map Keyword String)) {:a "b"})
(def (p :type Person) {:name "a"})
(def (order :type Order) (Order 1 2))
(def (shape :type Shape) (dot))
(def (cell :type (Atom Integer)) (atom 1))
```

```text types
(if ready 1 "a")                                   => (or Integer String)
(if ready 1)                                       => (or Integer nil)
(if ready 1 2)                                     => Integer
(if ready 1 2.5)                                   => Number
(if ready 1 (throw (new System.Exception "x")))    => Integer
(when ready 1)                                     => (or Integer nil)
(cond ready 1 :else "a")                           => (or Integer String)
(match shape (circle r) r (dot) 0)                 => Integer
(try 1 (catch System.Exception e "a"))             => (or Integer String)
(do 1 "a")                                         => String
(let [c (circle 1)] c)                             => Shape
(circle 1)                                         => circle
(loop [n 0] (if (= n 3) n (recur (+ n 1))))        => Integer
(?? maybe "z")                                     => String
(and ready ready)                                  => Boolean
(:id order)                                        => Integer
(:note order)                                      => unknown
(:name p)                                          => String
(:nick p)                                          => (or String nil)
(get names :a)                                     => (or String nil)
(get names :a "z")                                 => String
(:a {:a 1})                                        => Integer
(:z {:a 1})                                        => nil
(first xs)                                         => (or Integer nil)
(nth xs 0 0)                                       => Integer
(map inc xs)                                       => (LazySeq Number)
(map (fn [x] (str x)) xs)                          => (LazySeq String)
(filter odd? xs)                                   => (LazySeq Integer)
(conj xs "a")                                      => (List (or Integer String))
(+ 1 2)                                            => Integer
(+ d 1)                                            => Number
(/ 4 2)                                            => Number
(plain 1)                                          => Integer
(stated 1)                                         => String
(await (later))                                    => Integer
(deref cell)                                       => Integer
(swap! cell inc)                                   => Integer
(expect String maybe)                              => String
(case 1 0 0 1)                                     => Integer
```

What the table shows:

- **Branches join.** Equal types stay as they are, different numbers become `Integer` or `Number`, collections of one kind
  join their items, and anything else becomes an `(or ...)`. A branch that isn't written gives `nil`, and one that only throws adds nothing. If a branch is
  unknown, so is the whole. More than three members become unknown.
- **A name widens.** `(let [c (circle 1)] ...)` shows `c` as a `Shape`.
- **A lookup adds `nil`** unless the key is known to be there, or a default is given.
- **Arithmetic** keeps the type if every argument is an `Integer`, a `Decimal` or a `Double`, and all are the same. It's a
  `Number` otherwise, as is every division.
- **A call** gives what `:returns` says, or else what the body gives.

Status: holds, apart from F2 to F4 and F6. Tests: `TypeSpecTests`, `TypeInferenceTests`, `EverydayInferenceTests`.

**F2. `reduce` with no start can give `nil`.** With an empty collection it gives `nil`, so its type has to include it.
Status: gap.

```lisp missed
(defn number [(n :type Number)] :returns Integer 1)
(defn f [(xs :type (List Integer))] :returns Integer (number (reduce + xs)))
(f (list))
```

**F3. A name with no item is `nil`.** In `[a b c]`, a name past the end of the sequence is `nil`. Its type has to include
`nil`, unless a tuple says how many items there are. Status: gap.

```lisp missed
(defn text [(s :type String)] :returns Integer 1)
(defn f [(v :type (Vector String))] :returns Integer (let [[a b c] v] (text c)))
(f ["a"])
```

**F4. What `&` takes in a pattern is a sequence or `nil`.** If the type of what's taken apart is unknown, the checker says
it's a `List`. It may be another sequence, or `nil` if nothing is left. Status: gap.

```lisp missed
(defn listed [(l :type List)] :returns Integer 1)
(defn f [v] :returns Integer (let [[a & more] v] (listed more)))
(f [1 2])
```

**F5. Forms with no rule.** These are unknown, although their parts are known. Status: gap.

```text types
(:a names)                                         => unknown
(using [z (new System.IO.MemoryStream)] 1)         => unknown
(fstr "a")                                         => unknown
(fn [(x :type Integer)] :returns String "a")       => unknown
```

Also, calling a parameter declared as `(fn [A] B)` is unknown. M1 says that what it gives isn't checked, so giving it the
type `B` would break P1 unless the run checked it too. Undecided.

**F6. Queues of different items don't join.** A queue has to match its item type exactly (R5), so `(if t a b)` with a
`(stm/Queue Integer)` and a `(stm/Queue String)` has to be an `(or ...)` of the two. It's a queue of both items, which
neither value fits. Status: gap.

```lisp false-alarm
(require lispish.stm :as stm)
(defn taken [(q :type (stm/Queue Integer))] :returns Integer 1)
(defn f [(a :type (stm/Queue Integer)) (b :type (stm/Queue String))] :returns Integer (taken (if true a b)))
(f (stm/queue-of Integer) (stm/queue-of String))
```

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

```lisp false-alarm
(defn text [(s :type String)] :returns Integer 1)
(defn f [(x :type (or (List Integer) (Seq String)))] :returns Integer
  (if (list? x) (text (first x)) 0))
(f (list "a"))   ; runs, but both modes report that (first x) is (or Integer nil)
```

The list `("a")` fits `(Seq String)`, and it's a list, but `(Seq String)` was dropped. `(or Int32 Ratio)` tested with
`(matches? Integer x)` goes wrong in the same way: `3000000000` fits `Ratio` and not `Int32`.

### What each test says

`x` is a name. `k` is `(:key x)`, `(get x :key)` or `(get x "key")`.

| ID | Test | Passed | Failed | Status |
|---|---|---|---|---|
| N3 | `(some? x)`, `(some? k)` | not `nil` | `nil` | holds |
| | `(nil? x)`, `(nil? k)`, and `(= x nil)`, `(= k nil)` | `nil` | not `nil` | holds |
| N4 | `(matches? Q x)`, `(matches? Q k)` | fits `Q` | doesn't fit `Q` | gap: N2, N7 |
| | a built-in predicate, such as `(string? x)` or `(string? k)` | fits its type | doesn't | gap: N2 |
| | `(Order? x)`, `(Order? k)`, for a record or a case | is an `Order` | isn't | gap: N6 |
| | `(= x literal)`, `(= k literal)` | can equal the literal | isn't that literal | gap: see below |
| | `(has? x :key)` | `(:key x)` is there | nothing | holds |
| N5 | `(not t)` | what `t` says if it failed | what `t` says if it passed | holds |
| | `(and t u)` | both | what `t` and `u` both say on failing, as an `or` | holds |
| | `(or t u)` | what both say on passing, as an `or` | both failed | holds |
| | `(f x)`, `(f k)`, where `f` is one function of one parameter and its body is one test | what the body says | the same | holds |
| | anything else | nothing | nothing | |

`/=`, `!=` and `not=` are `=` with the columns swapped. Numbers of different types can be equal, so `(= x 1)` has to keep a
`Double`, and does. It goes wrong for a `one-of`: with `x` an `(or (one-of 1 2) Symbol)`, `(= x 1.0)` drops the `one-of`,
so both modes report that `x` is a `Symbol` in code that runs. For a value of unknown type, `symbol?` says nothing, and `list?` says only that it's a sequence.

Tests: `A_test_narrows_what_it_tests`, `A_test_says_something_in_both_branches`, `What_is_left_is_judged`.

**N6. The test must be the one it looks like.** A name like `Order?` narrows only if it is the predicate that
`defrecord` or `defunion` made. Status: gap. The code goes by the name, so a program's own `Order?` narrows too:

```lisp false-alarm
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

  ```lisp false-alarm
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

```lisp missed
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

```lisp false-alarm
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
- `x` after a call to a function that is declared `:returns Nothing`, or after a `cond` with a clause that throws.
- A test that was given a name: `(let [ok (some? x)] (if ok ...))`.
- Another name for the same value: `(let [y x] (if (some? x) (text y) 0))`.
- `x` in `(case x ...)`, and two names compared with `=`.

## The coverage of `match`

`MatchCoverage` decides which values no clause takes. `match`, `lispish check` and editors all ask it
([ADR 0009](../adr/0009-one-coverage-engine-in-csharp.md)).

**C1. Which values have to be covered.**

| What is matched | Loose, and when it runs | Strict also |
|---|---|---|
| A union, going by its patterns | every case | |
| A parameter declared as one case | that case only | |
| `true` and `false` | both, if two clauses are for a Boolean | both, if its type is `Boolean` |
| A list or vector | empty and not empty, if two clauses are for lists | the same, if its type is a list or vector |
| A `defenum` or `one-of` | | every value |
| A .NET enum | | every value, and `:else`, as it can hold a number with no name |
| `(or A B)` | | every member, `nil` included |
| A field of a union's case, or an item of a list whose clauses are judged | every value, even if only one clause looks at it | |
| A field of a record | | every value, if a clause looks at it |

What loose mode requires is an error as soon as the `match` runs, even if the value would fit. What only strict mode
requires is an error when a value arrives that no clause takes.

```lisp reported
(defunion Shape (circle (r :type Integer)) (dot))
(defn f [s] :returns Integer (match s (circle r) 1))
```

**C2. What a clause covers.** A name, `_` and `:else` cover everything. A case covers what the patterns of its fields
cover. A literal covers itself. `(or ...)` covers what any part does. These cover nothing, as only running can tell:

- a clause with `:when`
- a type pattern with properties, such as `(String s :Length 1)`
- `?`, `not`, `app`, `==`, and an `and` of more than one test

**C3. Clauses that never run.** Here, an earlier clause is one with no `:when`.

| Clause | Reported as |
|---|---|
| An earlier clause covers the same whole case or type, such as a second `(circle q)` | an error in both modes, which also stops the program |
| Earlier clauses take all that it does in any other way, such as `1` after `_` | a warning in both modes |
| It's for another type than the union whose cases the other clauses name | an error in both modes, which also stops the program |
| No value of the matched type fits it, and that type is an `(or ...)`, a record or `Boolean` | a warning in strict mode |
| The same, for any other type, such as a `String` matched with `(Integer i)` | nothing. Undecided |
| `_` or `:else` after every case is covered | nothing |

Status of C1 to C3: holds. Tests: `MatchCoveragePropertyTests`, `MatchCoverageTests`.

**C4. A type pattern takes what fits its type.** `(Double q)` takes what fits `Double` (M1), so it covers a declared
`Double`. The same goes for every type, so `(Int32 q)` takes `5`, and the first of `(Int32 q)` and `(Int64 q)` that fits
wins. Status: holds.

```lisp reported
(defn f [(c :type (or System.DateTimeOffset String))] :returns Integer
  (match c (System.DateTimeOffset q) 1 (String s) 2))
(f System.DateTime.Now)
```

**C5. Types with too many values to list.** `(match n 1 "one")` with an `Integer` isn't reported in strict mode, although
any other number fails. In a field, it is (C1). Undecided.
