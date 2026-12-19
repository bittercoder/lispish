# Common Lisp examples, run on Lispish

A survey of the 140 top-level forms in [Learn X in Y minutes: Common Lisp](https://learnxinyminutes.com/common-lisp/),
each fed verbatim to the Lispish REPL (comments stripped), in order, with each form run after the earlier ones that
succeeded. "Works" means it evaluated without error, not that it printed what Common Lisp prints.

**Result: 37 of 140 evaluate** (before the work below; 140 of 140 now with the module, see the end). Most failures are one of a small number of causes, listed below by how much each one
would unlock. Lispish is Clojure-flavoured, so some of these are deliberate differences and are marked as such: the
question for those is whether to add a Common Lisp spelling, not whether Lispish is wrong.

## What works as written

Atoms and keywords (`10`, `:thing`), `+ - * / mod`, ratios (`1/3`), big integers (printed with an `N` suffix),
`quote` and `'`, `nil`, `not`, `or`, `=`, characters (`#\A`, `#\λ`), strings with escapes, `cons`/`list`/`append` on
lists, `lambda`, `((lambda ...))`, `apply` with a lambda, nested `#| |#` comments, and `(defmacro while ...)` with a
quasiquote body (it *defines*; see below for why it cannot run).

## What fails, and why

### 1. The names are different (done: the `common-lisp` module; `gethash`/`aref`/`elt`/`format ~A` aside)

| Common Lisp | Lispish today | Forms affected |
| --- | --- | --- |
| `t` | `true` (`t` is unbound; `false`/`nil` are separate) | 3+, cascades into `and`, `if`, `member` |
| `defun`, `defparameter`, `defvar` | `define` | ~15 |
| `mapcar` | `map` (already takes several lists) | 2 |
| `remove-if-not` / `remove-if` | `filter`; there is no `remove` | 1 |
| `every`, `some`, `evenp`, `oddp`, `1+` | `every?`, `some`, `even?`, `odd?`, `inc` | 4 |
| `funcall` | none needed: `(f x)` works for any function value | 2 |
| `#'f` | `f` (`#'` is not read; `#` is rejected as a symbol) | 6 |
| `equal`, `eql` | `=` / `equals` | 5 |
| `butlast` | missing | 1 |
| `expt`, `pi`, `log` | `System.Math:Pow`, `System.Math:PI`, `System.Math:Log` | 2 + the canoe example |
| `elt`, `aref` | `nth` (arguments reversed, lists only), `.Chars` for strings | 2 |
| `concatenate 'string/'list/'vector` | `str`, `concat`; `concat` fails on strings | 4 |
| `union`, `intersection`, `set-difference`, `adjoin`, `member` | `mutable-set` plus LINQ methods; no list versions | 5 |
| `setf` | `set!` | 5 |
| `format nil "~A"` | `format` takes .NET `{0}` templates; `~A` is not understood | 4 |

*How:* none of these need evaluator work. A `common-lisp` module (see [modules](../site/modules.md)) that a program
opts into with `(require common-lisp :refer (...))` holds the aliases (it ships in the assembly, as `src/Lispish/lib/common-lisp.lsp`), so the core namespace stays Clojure-like. Where a name
already means something else (`remove`, `equal`) the module can define the Common Lisp meaning. `#'f` is a reader
change, done: it reads as `f`, since Lispish is a Lisp-1.

### 2. Reader syntax that is not read

| Syntax | Today | Proposal |
| --- | --- | --- |
| `#b111`, `#o111`, `#x111` | `0x111` works, others are unbound | add `#b`/`#o`/`#x` and `0b`/`0o` to the number reader |
| `3.14159d0`, `s0` | unbound symbol | read the exponent markers `d0`, `s0`, `f0` as double and float |
| `#C(1 2)` | not supported | read as `System.Numerics.Complex`; `+`, `*` need complex arms |
| `#(1 2 3)` | `#` unbound | read as an immutable vector (see item 4) |
| `#λ` | parse error (`#\x3bb` works) | accept `#\uXXXX` as the string escape already does |
| `*AΛB*` earmuffs | untested; the reader should accept them since `*` is a symbol character | add a test |

### 3. Forms that need real evaluator work

* **Local mutation (done: `set!` takes a symbol; `setf` is still to do).** `(let ((v 10)) (setf v 2))` and `(set! v 2)` fail: `set!` only assigns to `.Member` and
  `Type:Member` places. Assigning a local or global is the most-used thing in the page's loops and counters, and it
  is also what a `while` macro would need. *Proposal:* let `set!` take a symbol, and add `setf` as `set!` plus
  `(setf (gethash k m) v)` places, expanded through a `defsetf`-style table in `core.lsp`.
* **`let` binding syntax (done in the module: `let`, `let*`, and `cond` clauses; a module may define `let`/`cond` macros, which apply only to code written outside templates and core.lsp).** Common Lisp writes `(let ((a 1) (b 2)) ...)`; Lispish writes `(let (a 1 b 2) ...)` and
  reports `let: expected a name to bind`. *Proposal:* the `common-lisp` module's `let` accepts the nested form and
  expands to the flat one; `let*` becomes an alias for Lispish's `let`.
* **`loop` (`while` is done, in `core.lsp`).** Both `(loop :for ... :collect ...)` examples fail, and so does the `while` macro body. Lispish has
  `dotimes`, `doseq` and tail calls but no `loop`/`while`. *Proposal:* write a `while` in `core.lsp` first (it is the
  smallest, and it unlocks the macros example); then a `loop` macro covering `for/from/to/in/across/then/collect/
  finally/return/while/do`, which is a self-contained macro in Lispish, not C#.
* **Multiple values.** `values`, `multiple-value-bind` and the two-valued `gethash` do not exist. Lispish already
  returns `(false nil)` from `.TryGetValue`. *Proposal:* represent `values` as a lightweight tuple that
  destructures in `multiple-value-bind` and behaves as its first element elsewhere; `gethash` then returns
  `(values v found)`.
* **Dotted pairs (done, in the module).** `(cons 'a 'b)` is a type error in the language because `cons` requires a list
  as its second argument. The `common-lisp` module exports `cons`, `car` and `cdr` over the `pair` type, and `require
  :refer` may now replace a core-defined name with the module's. Without the module nothing changes. Limitation: the
  replacement is global (one binding per name), so core library code and other modules calling `cons`, `car` or `cdr`
  also get the module's; making it local to the requiring scope would need per-scope name resolution in the evaluator.
* **`&optional` and `&key` (done).** `define` and `lambda` take `&optional name`, `&optional (name default)`,
  `&key name` and `&key (name default)`; defaults are evaluated at the call and see earlier parameters, keywords bind
  from `:keyword value` pairs, and an unknown keyword, odd pair list or unknown `&` marker is an error. `&key` cannot be
  combined with `&`. Macros, generics and methods still take plain parameters only, and reject any `&` marker.
* **`typecase`.** `case` matches values, not types. *Proposal:* `typecase` clauses reuse the type names `defmethod`
  dispatch already understands (`(defmethod describe ((x int)) ...)`).
* **`cond`.** Takes flat `test result` pairs with `:else`; Common Lisp's `((test) result)` clauses and `(t ...)` fail
  with "cond expects pairs". Same module-level fix as `let`.
* **`describe`, `type-of`, `intern`, `gensym` with a printed name.** `describe`/`type-of` are unbound (`(.GetType x)`
  works), `symbol`/`intern` is unbound. Easy to add in `core.lsp`.

### 4. Data structures

* **Arrays and vectors.** No `make-array`, `aref`, `vector`, `vector-push-extend`, or `#(...)` literal. Lispish has
  `System.Collections.Generic.List<T>` through `new`, and the collections design calls for immutable vectors next.
  *Proposal:* build the immutable vector first, then `make-array` over `List<T>` (adjustable, with a fill pointer
  mapped to `Count`), and a two-or-more dimensional array over `System.Array`.
* **Hash tables.** `mutable-dict` and `get` with a default exist; `make-hash-table` and `gethash` do not. Aliases plus the
  multiple-values change above.
* **Structs.** `defstruct dog name breed age` has no counterpart by that name, but `defrecord` gives
  `dog`, `dog-name` and `dog?` with positional construction. *Proposal:* a `defstruct` macro over `defrecord` that
  also builds `make-dog` with keyword arguments (needs `&key`) and `dog-p`.

### 5. Classes (section 7)

(Done, in the module.) `defclass`, `make-instance`, `defmethod` (which makes its generic) and `describe` are in the
`common-lisp` module; see [the guide](../site/common-lisp.md). The module can define `defclass` and `defmethod` as
macros, as it does `let` and `cond`, with no other change to the core. A class is a real .NET class named in PascalCase
with `object` properties, kept in a table in the module; the generic functions made by `defmethod` are the module's own
(a table of methods chosen by class precedence, with `:before` and `:after`), not the core's `GenericFunction`, which
dispatches on built-in and record types only. `typep` is a macro and reads `satisfies` only when the type is written out
in the call (a macro cannot be a value, so `cl-typep` is exported as the function). `:default-initargs` forms are run only
for a key left out. Done: `slot-value` (and its `setf`), `:default-initargs`, `:around`, `call-next-method`, `next-method-p`.
Not done: `change-class`, slot `:allocation`, `defgeneric` with options, and `print-object`.

### 6. Macros (section 8)

Both `while` macros define successfully but cannot run: the first needs `tagbody`/`go` (not planned: no non-local
jump), the second needs `loop`. With a `while` in `core.lsp` (item 3) the second runs as written once `loop` is
aliased to it, and the lesson of the section (`gensym`, `,` and `,@`) already works: `(gensym)` yields `G__1`, and
`` `(x ,a ,@(list 1 2)) `` gives `(x 1 1 2)`.

### 7. Differences that are not bugs

* Symbols keep their case (`'foo` prints `foo`, not `FOO`); `(intern "aaa")` has no `|aaa|` form. Keeping case is
  the better default for a .NET language, and I would not change it.
* Big integers print with an `N` suffix (`9999999999999999999999N`), and `=` between `3` and `3.0` is `true` as in
  Common Lisp.
* `(format t ...)` returning `NIL` rather than printing the string: Lispish `format` returns a string, `println`
  prints.

## Suggested order

1. (Done) A `while` macro in `core.lsp`, and `set!` on locals. Unblocks loops and counters, the most common gap.
2. (Done) `&optional` and `&key`. Unblocks four function examples and the `defstruct` constructor.
3. (Done: `site/common-lisp.md`; gaps listed there) A `common-lisp` module of aliases (`defun`, `t`, `mapcar`, `funcall`, `#'`, `equal`, `1+`, `butlast`, set
   operations, `concatenate`), plus the nested `let` and `cond` forms. This alone moves roughly 50 forms to passing.
4. (Done, in the module) `values`/`multiple-value-bind`, `gethash`/`make-hash-table`/`setf gethash`, `typecase`, `typep`, `type-of`, `intern`.
5. (Done, in the module) `loop` and `return`, `dolist`, `defstruct`, and `format` with a destination of `nil` or `t`. `dolist`, `dotimes` and `loop` catch `(return)`. The module exports its own `dotimes` (core's is untouched), and `dolist`/`dotimes` use the `cl-block` macro (a `try`, not a function), so `await` still works in their bodies (but not in `loop`); `do` does not catch `return`.
6. (Done) Number reader syntax (`#b`, `#o`, `d0`, `#\uXXXX`), then complex numbers.
7. (Done) Vectors (immutable, `#(..)`) and `make-array`, `aref`, `elt`; the rest of the immutable collections is still to do.
8. (Done, in the module) `defclass`, `make-instance`, `defmethod` and `describe`.

## How this was measured

The page's code block was split into top-level forms (comments stripped), and each was run in a fresh REPL
process, preceded by every earlier form that had succeeded. A form that depends on an earlier failure therefore also
fails, so the 103 failures overstate the number of distinct problems; the seven groups above are the distinct causes.

## Measured with the module

`tests/Lispish.Tests/CommonLispTutorialTests.cs` runs the 140 forms in order in one evaluator after requiring the
module, and pins the indexes that still fail (`Fixtures/common-lisp-tutorial-forms.json`), so a regression or a new
pass fails the test until the list is updated. Without the module 37 of the 140 pass; with the step-3 module 78; now
87 with `values` and types; 90 with `&body` read by the macros; 108 of 140, with `&body`, `dolist`, `format` with a
destination of `nil` or `t`, `defstruct` and `loop`; 128 of 140, with the reader syntax (`#x`, `#b`, `#o`, `d0`/`s0`,
`#C(..)`, `#\uXXXX`, `#(..)`), immutable vectors, and `elt`, `aref`, `make-array` and `vector-push-extend`; 137 of 140,
with `defclass`, `make-instance`, `defmethod`, `initialize-instance :after` and `describe`. Now 140 of 140, with `cons`, `car` and `cdr`
(dotted pairs), which the module shadows over core's once referred.

## defmethod and core generics

The module's `defmethod` extends a name that is already a core generic function (such as `empty?` or `number?`) with a core method instead of replacing it, so core's own methods keep working. Any other name gets the module's own generic. For a core generic the specialisers are core types (`integer`, `character` and `null` map to `int`, `char` and `nil`; record types work), and `&rest`, qualifiers (`:before`, `:after`, `:around`) and `defclass` classes are rejected with an error.
