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
| `Double`, `Single`, `Decimal` | Only a value of that type. `1` doesn't fit `Double`, though it's converted where it's passed (M1-e) |
| `Ratio` | Integers too, as `(/ 4 2)` is `2`. `1.0` doesn't fit `Integer` |
| A .NET type | A value of that type, or of one that derives from it or implements it. The exceptions are M1-a to M1-d |
| `(suggest ...)` | Every value |
| `{:k T}` | Any map whose `:k` fits `T`. Other keys are allowed |
| `(fn [A] B)` | Anything that can be called. What it takes and returns is checked at each call, not here. M1-e |
| `(LazySeq T)`, and `(Seq T)` for a lazy sequence | Any lazy sequence. Its items aren't looked at |
| A type variable with no constraint | Every value |

The body of a function gets a value that fits its parameter's type. A value that doesn't fit is converted first, where
M1-e allows it. What's given to .NET is converted, as .NET does it: an argument of a
.NET method, the result of a class's own method, and what is put in a property or a `Dictionary<string,double>`.

```lisp clean
(defn area [(w :type Double) (h :type Double)] :returns Double (/ w h))
(area 1 3)
```

- Exception M1-a: a keyword given for a .NET enum becomes the enum's value, also where the enum is one choice of an
  `(or ...)`. It stays a keyword if another choice takes it as it is.
- Exception M1-b: an integer fits a sized integer type, such as `Int32`, if it's in the type's range. It also fits
  `System.Numerics.BigInteger`. A character fits `System.Text.Rune`.
- M1-f: **size.** A `cast` or `as` to a sized integer type, or a value passed, returned or bound where one is declared,
  gets that size. The size is no part of the value: it fits, equals and hashes as it did without one, so an unsized
  integer in range still fits. `type-of` names it, and `+`, `-`, `*` and `/` of two sized integers give a sized one,
  which is an error to overflow. What a list, vector, set, map, tuple, shape or generic record holds gets its size in
  a copy, at any depth, and the value given is unchanged. A lazy sequence sizes each item as it is used. The first
  value of an atom or tref gets a size when its type is claimed. A type pattern such as `(Int32 i)` binds a sized `i`,
  and `matches?` sizes nothing. A .NET parameter that is a number or a type parameter is given the size's .NET type, so
  a generic .NET object made from one, such as a `Tuple<int>`, is not equal to one made from a plain integer.
  `System.UInt64` has no size. The relation and the checker don't know of sizes, and `check` infers an `Integer` from
  the arithmetic of sized integers. What `get`, or a key, reads from a mutable dictionary of sized integers has the
  size, and what is read from it in another way, as by walking it, has none.
- Exception to M1-f: a collection is walked, and copied where an item needs its size, at each sized parameter that it
  arrives at, unless it's the same value as before. A loop that grows one with `conj` or `assoc` and passes it on each
  time takes time that grows with the square of its length. The caller's collection is left as it is, so knowing what of
  a new one was sized already would cost every `conj` and `assoc`, in programs with no sizes too.
- Exception M1-g: a mutable .NET value, such as an array, `List<T>` or a mutable dictionary, is never copied. What is
  read from it is a plain integer, as all that .NET returns is. Items added to a collection with `conj` or `assoc` have
  no size until it is passed again.
- Exception M1-c: a function fits a delegate type, such as `System.Func<Int32,Int32>`, if the delegate can call it. The
  body gets the function.
- Exception M1-e: a keyword, map, set or vector given for a `fn` type that asks something of it becomes a function that
  looks up as it does. It is then not equal to what was given. It stays as it is if another choice of an `(or ...)` takes
  it.
- Exception M1-d: a collection fits a read-only collection interface, such as `IReadOnlyList<Int32>`, if its items fit.
  A map fits the dictionary ones. The body gets the collection. A .NET union type takes what one of its cases takes.
- M1-e: **implicit conversion.** This isn't part of fitting, and no type holds more values because of it. Where a value
  is passed to a parameter, stored in a record field or returned, including through a function held to a `fn` type (P6),
  and doesn't fit, it's converted if C# or .NET would
  convert it implicitly: a whole number to `Double`, `Single` or `Decimal`, a `Single` to `Double`, and an `op_Implicit`
  of either type. The converted value then has to fit, constraints included. A number with no exact value in the target
  is an error. So is a value that two choices of an `(or ...)` could each convert. Nothing is converted inside a
  collection, by `def`, `set!`, `expect`, `matches?` or a pattern, or for a parameter's default.
- M1-f: **filters.** A parameter or a record field says which arguments it takes, with `:filter` and a list of `:exact`,
  `:derived` and `:converted`. `:strict true` is `[:exact :derived]`. A value arrives as `:exact` if it's of the declared
  type itself, as `:derived` if it fits otherwise, and as `:converted` if M1-e would convert it, or it's a keyword for an
  enum. An argument that arrives a way that isn't listed is refused, before anything is converted. A filter that nothing
  could pass is an error where it's written. A filter belongs to the parameter and isn't part of its type.
- M1-g: **other filters.** `:rejects` names types that a parameter refuses, by the type of the argument itself. `:filter`
  may be a pure function of that type's name and the way, and a falsy answer refuses the argument. One parameter takes
  one of `:strict`, `:filter` and `:rejects`.
- M1-h: **added conversions.** `:accepts` gives a type and a converter. A value of that type that doesn't fit, or that
  the filter refuses, is passed to the converter, and the result has to fit without another conversion. A converter with
  a known effect, or one that reads what can change, is an error where it's written. One that calls what isn't known, such
  as a .NET method, isn't. Strict mode takes a value of a listed type to arrive well, and runs no converter.
- M1-i: **the program's own conversions.** `defconversion` says how to make one type from another, and M1-e uses one that
  isn't `:explicit` before any conversion of C#'s or .NET's. A conversion is from the value's own record, or else its
  union, and no two are chained. One that isn't `:explicit` is an error where it's written unless it's pure. `cast` uses
  both kinds. `:accepts` with a type alone uses either kind, or a .NET operator. Strict mode takes a value that has a
  conversion to arrive well, and runs none. What `:accepts` or `cast` may run counts in the effects of what runs it.
  Gap: `lispish check` does not count these effects, as it has run no `defconversion`.
  A conversion is replaced only by a later reading of it, as when it is entered again at the REPL.
- Exception to M1-i: a .NET method that is given a value uses no `defconversion`.
- Exception to M1-g: strict mode runs no filter function. It reports what `:rejects` names for a written value, and for a
  name declared as `Integer`, `String`, `Double` or `Decimal`.
- Exception to M1-f: strict mode reports a derived value that isn't let in only where its class is known to derive from
  the declared one. A record that belongs to a union, and a value that satisfies a protocol, are reported as the program
  runs.
- Exception to M1-e: strict mode reports such a number only where it's written out. One that is worked out while the
  program runs is found then.

```lisp missed
(defn half [(n :type Double)] :returns Double (/ n 2.0))
(defn run [(n :type Integer)] :returns Double (half n))
(run 9007199254740993)
```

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
| Maybe, as a *declared* type is broader: a narrower number, a key that may be missing | | reported, except as in P3-e to P3-g |
| Maybe, for any other reason, such as a `where` test, or a broader type that was inferred | | |
| The type is unknown, for an argument | | reported, except as in P3-c and P3-h |
| The type is unknown, for a declared result | | reported, except as in P3-c and P3-h |

## Promises

These are about every program, not only the ones in the tests.

**P1. Truth.** If the checker infers `T` for `e`, and running `e` gives `v`, then `v` fits `T` at that moment.

- Exception P1-a: what is read from a .NET array or collection declared as `(Array T)` or `(Seq T)`. The items are
  checked when it's given, and .NET can change them later, including to `nil` in a `String[]` or to a number outside a
  bound. From [ADR 0013](../adr/0013-a-container-keeps-its-type.md). Strict mode reports a `.SetValue` or a `set!` of an
  `.Item` that it can see on a declared `(Array T)`, but not one made elsewhere:

  ```lisp missed
  (defn spoil [(a :type Array)] :returns Any (.SetValue a "a" 0))
  (defn number [(n :type Integer)] :returns Integer n)
  (defn f [(xs :type (Array Integer))] :returns Integer (spoil xs) (number (?? (first xs) 1)))
  (f (expect (Array Integer) (System.Linq.Enumerable:ToArray<Object> [1])))
  ```

- Assumes that the types stated for built-in functions are right, as nothing checks them. A `LispishType` attribute on a
  C# method is checked when the method returns, but not for a method that returns a task, or for `out` and `ref`
  parameters.
- Status: holds. A type argument of an atom, a tref or a mutable dictionary stays true, as the container keeps it and
  refuses a write of anything else, also one made through a broader type. From
  [ADR 0013](../adr/0013-a-container-keeps-its-type.md).

**P2. No false alarms.** If loose mode reports that a value doesn't fit, running that code always raises an error.
From [ADR 0002](../adr/0002-types-are-optional-and-checked-as-the-program-runs.md).

- Code that never runs can be reported. The promise is about what happens if it does run.
- Exception P2-a: collections whose items can never fit are reported, although an empty one would be accepted. Giving a
  `(List String)` to a `(List Integer)` parameter is an example. A lazy sequence is reported too, although it's accepted
  whatever it holds, and fails only when an item is used. ADR 0002 doesn't mention this exception.
- Status: holds.

Exceptions. These are reported in both modes although the code runs, as each finds a likely mistake:

| ID | Reported | Why it runs |
|---|---|---|
| P2-b | A function given for `(fn [A] B)`, if what it takes or gives can never fit, or it takes another number of parameters | The run accepts the function (M1), and checks it only when it's called |
| P2-c | A key of the wrong type looked up in or removed from a typed mutable dictionary, as with `.ContainsKey` | Nothing is put in the dictionary |

```lisp false-alarm
(defn name-of [(n :type Integer)] :returns String "a")
(defn keep-it [(g :type (fn [Integer] Integer))] :returns String "kept")
(keep-it name-of)
```

```lisp false-alarm
(defn f [(d :type (MutableDictionary String Integer))] :returns Any (.ContainsKey d :a))
(f (mutable-dict (Object Object) ("a" 1)))
```

**P3. Strict-clean means something.** If strict mode reports nothing, running the program never gives a declared
parameter or result a value that doesn't fit.

Exceptions, which strict mode doesn't report on purpose:

| ID | Not reported | Why |
|---|---|---|
| P3-a | A value that fails a `where` test | Only running the test can tell |
| P3-b | An argument of a .NET call, even one that can never fit, apart from the members of a typed dictionary | .NET picks the overload and converts as the program runs |
| P3-c | What `(expect Any x)` gives | The program has said that it takes anything |
| P3-d | A number that was inferred, given where a narrower one is wanted. An `Integer`, even a declared one, where a sized type such as `Int32` is | Each would be reported for ordinary arithmetic |
| P3-e | A plain `Map` given where a key is needed | It says nothing of its keys |
| P3-f | A broader type that was inferred, apart from a member of a union that branches make and that can't fit | Nothing that the program wrote is too broad |
| P3-g | A plain collection given for a typed one of its kind, such as a `List` for a `(List Integer)`, or a `Seq` for a `(Seq Any)` | Nothing is known of its items. A plain `Seq` can be a map, which `(Seq Any)` refuses |
| P3-h | An argument or result of unknown type where a `fn` or `Function` is declared | Any function is accepted (M1) |
| P3-i | The arguments of a call through a `Function` parameter | What it takes isn't declared |
| P3-j | A change that .NET makes later to an array or collection declared as `(Array T)` or `(Seq T)` (P1-a) | .NET writes can't be intercepted |

Status: gap. The gaps in P1 get past strict mode, and so do these:

- The run never checks a result declared as a type variable. Only `check` does. Strict mode reports an `Any` or an
  untyped parameter that is returned there. A name that `set!` changes anywhere in the file gets through.

  ```lisp reported
  (defn pick<A> [(a :type A) (b :type Any)] :returns A (if true b a))
  ```

- `=` between a .NET collection and a vector isn't reported where the collection is only known as a `Seq`, such as a
  parameter declared `Seq`.

**P4. No silence.** Every piece of code has a type, or is unknown for a reason that the checker can give.

- Status: holds. The reason is worked out when strict mode reports an unknown type. Test: `FixedPointTests`.

**P5. Modes only change reports.** A program runs the same in strict and loose mode. From
[ADR 0003](../adr/0003-strict-mode-only-changes-what-is-reported.md). Status: holds.

**P6. Declared types are enforced.** A value has to fit the declared type of a parameter or result at the moment it's
given: at every call, every return and every `set!`. From ADR 0002.

- It can stop fitting later, if it's something mutable.
- A function that arrives where a `fn` type is declared is held to it: each call has its count, arguments and result
  checked ([ADR 0014](../adr/0014-a-function-is-held-to-the-type-it-arrives-at.md)). It is then the same function to
  `=`.
- This enforces little for a type variable. The items of a lazy sequence are checked when they're used.
- An async function gives a task, so its result is checked as one: it does not fit `(fn [A] Integer)`.
- A function passed to .NET as a delegate is the same delegate each time that it's held the same way. A handler that
  `add!` takes is the same delegate however it's held, made from how it was first added, so that `remove!` finds it.
- A function inside a vector, list, map, set, tuple, shape, record or the lazy items of a sequence is held too, where the
  declared type says it is a function. So is one in an atom, a tref or a mutable dictionary that is given the type. The
  immutable parts around it are made again, and are equal to what was given.
- Exception P6-a: these are not held, as holding them would change equality or what other code sees. A keyword, map, set
  or vector standing for a function inside a value. A function in a .NET array or collection. A function used as the key
  of a map.
- Exception P6-b: a value that is nested too deeply to walk keeps the functions that far down as they are.
- Status: holds. Test: `HeldFunctionTests`.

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
- An atom, a tref or a mutable dictionary that keeps a type has to match exactly, as a queue does, when the program runs.
  One that keeps none is judged by what it holds, and then keeps the type. A parameter of `(Atom Any)` or `(TRef Any)`
  takes any, as does `Any` for a dictionary's keys or values. One that `new` or .NET made has .NET's types. From
  [ADR 0013](../adr/0013-a-container-keeps-its-type.md).
- `lispish check` says No for an atom or a tref of another type, and for a declared dictionary of another type. Strict mode
  also reports a plain one given where the type of its contents is declared, and one name passed as two types.
- Where `Integer` is declared on one side and `Int32` or `Int64` on the other, the run may accept the dictionary, so
  only strict mode reports it.
- `lispish check` asks the last two of the arguments of the program's own functions, positional or keyword, of a
  record's fields, of `def` and `set!` with a type, of a declared result, and of containers inside a type's arguments,
  a map, a shape or a tuple, such as a `(Vector (Atom Integer))`.
- A container is claimed once a call is known to be accepted, so a call refused for an argument, a keyword argument or a
  parameter rule claims none. A refused call of a held function claims none either. One container given two types by one
  call is refused before it keeps either. The same goes for what `expect`, `def`, `set!` or a result is given. Tests:
  `KeptContainerClaimTests`, `HeldFunctionTests`, `HeldValueGapTests`.
- A lazy sequence of containers claims them as it makes them, wherever it is in the declared type. One inside a value
  that a choice of two sequence types takes, as in `(Vector (or (LazySeq (Atom Integer)) (LazySeq (Atom String))))`, is
  neither checked nor claimed. Status: gap. A lazy sequence that is the value itself has each item held to the choices
  that the items before it fit. Tests: `HeldValueGapTests`.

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

**R11. `:exact` and `:derived`.** `(A :exact)` is the class `A` alone and `(A :derived)` what derives from `A`, at any
depth. For a class `B` that derives from `A`:

| Given | Wanted | Answer |
|---|---|---|
| `(A :exact)` or `(A :derived)` | `A` | Yes |
| `A` | `(A :exact)` or `(A :derived)` | Maybe |
| `(A :exact)` | `(A :derived)`, or the other way | No |
| `(B :exact)`, `(B :derived)` or `B` | `(A :derived)` | Yes |
| `(A :exact)` | `B` | No |

What `new` makes is `(A :exact)` where it is passed on as it is, through a name or not, and not once it has been put in
a collection or joined with another branch. A type that no value fits, or that the constraint adds nothing to, is an
error where it is written. A test for one of the two that fails leaves the other, if the type was `A`.

A `match` with a type pattern for `(A :exact)` and one for `(A :derived)` covers `A`.

Gaps: the checker reads a class that the file declares with `defclass` as `Any`, so it relates .NET classes only. For a
file's own class it reports just a `new` that is the argument to a function's parameter, written there or bound by `def`
or `let` to a name that nothing else writes. Its results, fields and containers are not judged, nor what is declared of
such a class. A `:exact` or `:derived` that a `defclass` makes useless is found when the program runs. Where a subject's
type has such a class and the `match` has a pattern for one, the checker does not judge which types are left.
Tests: `ClassConstraintTests`.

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
(:a names)                                         => (or String nil)
(using [z (new System.IO.MemoryStream)] 1)         => Integer
(fstr "a")                                         => String
(fn [(x :type Integer)] :returns String "a")       => (fn [Integer] String)
```

What the table shows:

- **Branches join.** Equal types stay as they are, different numbers become `Integer` or `Number`, collections of one kind
  join their items, and anything else becomes an `(or ...)`. Queues of different items don't join, as a queue has to match its item type
exactly (R5), so they become an `(or ...)` too. A branch that isn't written gives `nil`, and one that only throws adds nothing. If a branch is
  unknown, so is the whole. More than three members become unknown.
- **A name widens.** `(let [c (circle 1)] ...)` shows `c` as a `Shape`.
- **A lookup adds `nil`** unless the key is known to be there, or a default is given. Where the type that takes it
  accepts the `nil` and no other member, as `count` does for `(or Integer nil)`, strict mode reports another type,
  whether or not a declaration gave the items.
- **Arithmetic** keeps the type if every argument is an `Integer`, a `Decimal` or a `Double`, and all are the same. It's a
  `Number` otherwise, as is every division. A sized integer counts as an `Integer`.
- **A call** gives what `:returns` says, or else what the body gives. A call of a protocol's function gives the
  `:returns` that the protocol declares. A static .NET method that returns `void` gives `nil`.
- **A local of `let` that `set!` writes to** holds what it starts as or any value written to it. It is unknown if it
  may be `nil`, or if one of those values is unknown.
- **`cast` to a number type** gives that type.
- **`dosync-async`** gives a task, and **`reify`** a value of the one interface or class that it's written with. An interface or class that the program declares makes a value of that name, which is no value of the
  language's own types.
- **An accumulator of `loop` or `reduce` that starts as `[]` or `{}`** holds what is put in it.
- **`assoc`** keeps the type of a map or vector if what it adds is of the types held.
- **Recursion.** What functions that call themselves or each other give is assumed and then checked against their bodies,
  until the two agree. If they never do, it's unknown.

Status: holds. Tests: `TypeSpecTests`, `TypeInferenceTests`, `EverydayInferenceTests`.

**F2. `reduce` with no start can give `nil`.** With an empty collection it gives `nil`, so its type includes it, unless
the collection is written out with an item in it, or a tuple says that it has one.

```lisp reported
(defn number [(n :type Number)] :returns Integer 1)
(defn f [(xs :type (List Integer))] :returns Integer (number (reduce + xs)))
(f (list))
```

**F3. A name with no item is `nil`.** In `[a b c]` in a binding, a name past the end of the sequence is `nil`. Its type
includes `nil`, unless a tuple or a written vector or list says that there is an item for it. A pattern of `match` fits
only a sequence of its length, so its names are the items.

```lisp reported
(defn text [(s :type String)] :returns Integer 1)
(defn f [(v :type (Vector String))] :returns Integer (let [[a b c] v] (text c)))
(f ["a"])
```

**F4. What `&` takes in a binding is a sequence or `nil`.** If the type of what's taken apart is unknown, that is
`(or (Seq Any) nil)`.

**F5. Calling a function-typed name.** A call of a name that is itself declared `(fn [A] B)`, or `(or (fn [A] B) nil)`,
gives `B`, as the run holds the function to it (P6). The checker judges the arguments and their number against `A`.
What's given is converted as an argument of a parameter is (M1-e). A function that calls the name with items, such as
`map`, has the items judged, and their number.

- A function from a collection, a `deref` or a `match` isn't held, so what it gives is unknown.
- `B` that is `Any` or has a type variable is unknown.
- A copy of the name, as in `(let [h g] ...)`, is treated as unknown too.

```lisp reported
(defn f [(g :type (fn [Integer] Integer))] :returns Integer (g "a"))
```

```lisp clean
(defn f [(g :type (fn [Integer] Integer))] :returns Integer (g 1))
```

Status: holds. Tests: `HeldFunctionCheckTests`.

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

**N2. The passed branch keeps what may pass.** It drops a member only if the answer is No. A member that only may pass
is read as the type that was tested for, or kept as it is after `list?` or `symbol?`, which name no more exact type.
The failed branch follows N1 in the same way. Status: holds.

```lisp clean
(defn number [(n :type Integer)] :returns Integer 1)
(defn f [(x :type (or Int32 Ratio))] :returns Integer
  (if (matches? Integer x) (number x) 0))
(f 3)
```

### What each test says

`x` is a name. `k` is `(:key x)`, `(get x :key)` or `(get x "key")`.

| ID | Test | Passed | Failed | Status |
|---|---|---|---|---|
| N3 | `(some? x)`, `(some? k)` | not `nil` | `nil` | holds |
| | `(nil? x)`, `(nil? k)`, and `(= x nil)`, `(= k nil)` | `nil` | not `nil` | holds |
| N4 | `(matches? Q x)`, `(matches? Q k)` | fits `Q` | doesn't fit `Q` | holds |
| | a built-in predicate, such as `(string? x)` or `(string? k)` | fits its type | doesn't | holds |
| | `(Order? x)`, `(Order? k)`, for a record or a case | is an `Order` | isn't | holds |
| | `(= x literal)`, `(= k literal)` | can equal the literal | isn't that literal | holds |
| | `(case x v a ... b)`, `(case k ...)` | `a`: equals `v` | `b`: equals none of the values | holds |
| | `(has? x :key)` | `(:key x)` is there | nothing | holds |
| N5 | `(not t)` | what `t` says if it failed | what `t` says if it passed | holds |
| | `(and t u)` | both | what `t` and `u` both say on failing, as an `or` | holds |
| | `(or t u)` | what both say on passing, as an `or` | both failed | holds |
| | `(f x)`, `(f k)`, where `f` is one function of one parameter and its body is one test | what the body says | the same | holds |
| | anything else | nothing | nothing | |

`/=`, `!=` and `not=` are `=` with the columns swapped. Numbers of different types can be equal, so `(= x 1)` has to keep a
`Double`, and does. A `(one-of 1 2)` is kept by `(= x 1.0)`, as `1` equals `1.0`. For a value of unknown type, `symbol?` says nothing, and `list?` says only that it's a sequence.

Tests: `A_test_narrows_what_it_tests`, `A_test_says_something_in_both_branches`, `What_is_left_is_judged`.

**N6. The test must be the one it looks like.** A name like `Order?` narrows as the record's predicate only if it is the
predicate that `defrecord` or `defunion` made. A program's own `Order?` goes by its body, as any other function does.
Status: holds.

**N7. A narrowing ends when the value can change.** It lasts only while nothing can have changed what was tested.

- What a key holds is narrowed until a call that could write to it, unless it's a key of a map, shape or record, which
  can't change.
- What `matches?` found inside an atom, tref or mutable dictionary is narrowed until such a call.
- A call could write if it's a built-in that changes something, a .NET member, or a function that makes such a call.
  A function whose body the checker can't read could write.
- Inside a `fn`, which may be run later, and inside a loop that writes, such a narrowing doesn't apply.

Status: holds.

```lisp clean
(defn text [(s :type String)] :returns Integer 1)
(defn f [(d :type (MutableDictionary Keyword String))] :returns Integer
  (if (nil? (get d :k)) (do (put! d :k "a") (text (?? (get d :k) ""))) 0))
(f (mutable-dict))
```

A `matches?` with `(LazySeq T)` or `(Seq T)` passes a lazy sequence without looking at the items (M1), so it narrows
only to the sequence.

**N8. A name that `set!` changes isn't narrowed.** This goes by the binding, so a `set!` of one `x` says nothing of
another. The name is still judged by its declared type. With no declared type, nothing is known of it, and strict mode
doesn't report it as unknown, apart from a local of `let` whose type F1 gives. Status: holds.

### Where a narrowing applies

**N9.** A test narrows the code that runs only after that test gave that answer:

| Form | Narrowed code |
|---|---|
| `(if t a b)` | `a` if passed, `b` if failed |
| `(when t body...)`, `(unless t body...)` | the body, if passed or failed |
| `(and t u ...)`, `(or t u ...)` | each later part, if passed for `and` or failed for `or` |
| `(cond t a u b ...)` | `a` if passed, and everything after it if failed |
| A `cond` whose first clauses never return | everything after it in the same body, as their tests failed. If only one clause returns and the `cond` has `:else`, its test passed |
| `(match x p :when g a ...)` | see N10 |
| `(check-arg x t "...")` | everything after it in the same body, if passed |
| `(when t ... (throw e))`, and `unless` and `if` that end in `throw`, `raise-error` or a call declared `:returns Nothing` | everything after it in the same body, or after it in the file at the top level |
| A `:when` in `for` | the later bindings and the body, if passed |

A narrowing follows the binding and not the spelling, so an inner `x` isn't narrowed by a test of an outer one. A later
`def` or `defn` of the name ends it. Status: holds.

```lisp clean
(defn text [(s :type String)] :returns Integer 1)
(defn env [] :returns (or String nil) nil)
(def y (env))
(unless (nil? y) (raise-error "no"))
(def y "a")
(text y)
```

Tests: `The_name_has_no_type_elsewhere`, `A_guard_at_the_top_level_that_throws_narrows_what_follows`,
`NarrowingSoundnessTests`.

**N10. `match` on a name.** In the result of a clause, `x` is narrowed by that clause's pattern and guard, and by every
earlier clause that didn't match:

| Pattern | `x` in this clause | `x` in later clauses |
|---|---|---|
| A record or case, such as `(circle r)` | is a `circle` | isn't, if every field is a plain name and there is no guard |
| `nil` or a literal | nothing | isn't that value, if there is no guard |
| Any pattern with `:when g` | what `g` says on passing | nothing |
| A type pattern, such as `(String s)` | is a `String` | isn't, if the pattern is only a type and a name, and there is no guard |

A type pattern of a class or an interface of the program's says nothing. `(or (String v) (Integer v))` says what each
alternative says, joined. Status: holds. Tests: `TypePatternNarrowingTests`.

### What isn't narrowed

These are safe, as they only make the checker know less. Each can make strict mode report code that is right.

**N11.** These don't narrow, by choice:

- A test that was given a name: `(let [ok (some? x)] (if ok ...))`.
- Two names compared with `=`.

Undecided. Nothing says whether these should narrow:

- Another name for the same value: `(let [y x] (if (some? x) (text y) 0))`.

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
| Any other known type but `Any` | | every value (C5), in `case` too |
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
| No value of the matched type fits it, and the type is known and isn't `Any` | a warning in strict mode |
| `_` or `:else` after every case is covered | nothing |

Status of C1 to C3: holds. Tests: `MatchCoveragePropertyTests`, `MatchCoverageTests`.

**C4. A type pattern takes what fits its type.** `(Double q)` takes what fits `Double` (M1), so it covers a declared
`Double`. The same goes for every type, so `(Int32 q)` takes `5`, and the first of `(Int32 q)` and `(Int64 q)` that fits
wins. Status: holds.

```lisp reported
(defn f [(c :type (or System.DateTimeOffset String))] :returns Integer
  (match c (System.DateTimeOffset q) 1 (String s) 2))
(f (System.TimeSpan:FromDays 1.0))
```

**C5. Every known type has to be covered in strict mode.** This goes for any type but `Any`, whether it's declared or
worked out. Where the values of a type can't be listed, as with an `Integer` or a `String`, only a name, `_`, `:else` or
a type pattern that takes the whole type covers it. `case` needs a default in the same way, unless it lists every value
of a `Boolean`, an enum or a `one-of`.

Some things aren't judged:

- A value written out in the `match` or `case`, such as `(match 3 1 :one)`. More is known of it than its type.
- A shape that is matched with a `dict` pattern.
- A list, vector or tuple that has both list patterns and type patterns counts as covered by the type patterns.

Status: holds. Tests: `StrictCoverageTests`.

```lisp reported
(defn word [(n :type Integer)] :returns String (match n 1 "one"))
```

