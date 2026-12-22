# Lispish

<div class="hero">
<p class="headline">Be sensible at work.<br>Be <em>Lispish</em> at home.</p>
<p class="lede">An indulgent, Lisp-derived language on the .NET runtime, for the project that is yours alone. Macros, actors, error messages that teach, and every .NET library a call away.</p>
<p class="cta"><a class="button" href="getting-started.html">Get started</a> <a class="button outline" href="repl.html">Try it in your browser</a></p>
</div>
<pre class="repl"><span class="p">λ</span> (should-i-use-lispish? :project "work, with a team")
<span class="o">;=> false. Use C#, it's lovely. (really)</span>
<span class="p">λ</span> (should-i-use-lispish? :project "mine, all mine")
<span class="o">;=> true. Go on. You've earned it.</span>
<span class="p">λ</span> (sugar-level)
<span class="o">;=> 11 ; consult your dentist</span></pre>
<div class="courses">
<div><small>Course one</small><h3>Expressive macros</h3><p>Bend the language to the shape of your problem, not the other way round.</p></div>
<div><small>Course two</small><h3>Erlang-like actors</h3><p>Processes, mailboxes and supervisors, built in.</p></div>
<div><small>Course three</small><h3>Errors that teach</h3><p>Messages that say what went wrong, where, and what to try.</p></div>
<div><small>Course four</small><h3>Syntactic sugar</h3><p>So much of it. Your dentist has been warned.</p></div>
</div>
<div class="honest">
<div><h3>Use C# for work.</h3><p>If other people will maintain or extend it, write C#. It is a wonderful language and your colleagues will thank you.</p></div>
<div><h3>Use Lispish for you.</h3><p>For the side project, the tool, the game, the experiment: nobody to impress and nobody to hand it to. Just the joy of it.</p></div>
</div>

Lispish runs on .NET 10 and up, from a REPL or as `.lsp` files. The examples on these pages run in your browser, so
change the code and watch the result change.

```lisp
(define (square x) (* x x))

(map square (list 1 2 3))
;=> (1 4 9)

(System.Console:WriteLine (System.String:Join ", " (list "a" "b" "c")))
;out> a, b, c
```

## Where to start

New to Lisp? Read these in order. They assume that you know C#, and nothing about Lisp.

1. [S-expressions](s-expressions.md): the syntax, all of it.
2. [Forms and evaluation](forms.md): how code is run.
3. [Defining names](names.md), [Functions](functions.md) and [Quoting](quoting.md).

After those, take whichever chapter you need from the contents in the sidebar. [Getting started](getting-started.md) says how to
run the examples and install Lispish.
If you already know Clojure, [Lispish for Clojure developers](clojure.md) lists what differs.
There are also guides to [channels](channels.md) and [flows](flows-overview.md), [serving web APIs](web.md), [formatting code](formatter.md), [Parinfer](parinfer.md) and [setting up an editor](editor-setup.md).

## Coming from C#

Code is written as lists, with the operator or function first: `(+ 1 2)` rather than `1 + 2`. A .NET static member is
written `Type:Member`, and an instance member is written `.Member` with the object as its first argument. A dot also works
in place of the colon, so `System.Math.Max` is `System.Math:Max`, but it is less precise (see [Calling .NET](dotnet.md#members)).

```lisp
(System.Math:Max 3 7)
;=> 7

(.ToUpper "lispish")
;=> "LISPISH"
```

```compare csharp
Math.Max(a, b)
---
(System.Math:Max a b)
===
text.ToUpper()
---
(.ToUpper text)
===
new StringBuilder()
---
(new System.Text.StringBuilder)
===
var x = 1;
---
(define x 1)
===
x => x * 2
---
(=> x (* x 2))
===
test ? a : b
---
(if test a b)
===
$"Hello {name}"
---
($ "Hello {name}")
```

The [reference](reference/index.md) lists every name the language has, with how a call is written, what it does, its definition
and, for a macro, what a call of it expands to.
