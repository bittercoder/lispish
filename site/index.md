# Lispish

<div class="hero">
<i data-logo="hero"></i>
<p class="headline">Be sensible at work.<br>Be <em>Lispish</em> at home.</p>
<p class="lede">An indulgent, Lisp-derived language on the .NET runtime, for the project that is yours alone. Macros, concurrency, error messages that teach, and every .NET library a call away.</p>
<p class="cta"><a class="button" href="docs.html">Get started</a> <a class="button outline" href="repl.html">Try it in your browser</a></p>
</div>
<pre class="repl"><span class="p">λ</span> <span class="lispish-bracket1">(</span><span class="lispish-head">should-i-use-lispish?</span> <span class="lispish-keyword">:project</span> <span class="lispish-string">"work, with a team"</span><span class="lispish-bracket1">)</span>
<span class="o">;=> false. Use C#, it's lovely. (really)</span>
<span class="p">λ</span> <span class="lispish-bracket1">(</span><span class="lispish-head">should-i-use-lispish?</span> <span class="lispish-keyword">:project</span> <span class="lispish-string">"mine, all mine"</span><span class="lispish-bracket1">)</span>
<span class="o">;=> true. Go on. You've earned it.</span>
<span class="p">λ</span> <span class="lispish-bracket1">(</span><span class="lispish-head">sugar-level</span><span class="lispish-bracket1">)</span>
<span class="o">;=> 11 ; consult your dentist</span></pre>
<div class="courses">
<div><small>Course one</small><h3>Expressive macros</h3><p>Bend the language to the shape of your problem, not the other way round.</p></div>
<div><small>Course two</small><h3>Concurrency to spare</h3><p>Async, Erlang-like processes and supervisors, channels, flows, atoms, agents and transactions.</p></div>
<div><small>Course three</small><h3>Errors that teach</h3><p>Messages that say what went wrong, where, and often what to try.</p></div>
<div><small>Course four</small><h3>Syntactic sugar</h3><p>So much of it. Your dentist has been warned.</p></div>
</div>
<div class="honest">
<div><h3>Use C# for work.</h3><p>If other people will maintain or extend it, write C#. It is a wonderful language and your colleagues will thank you.</p></div>
<div><h3>Use Lispish for you.</h3><p>For the side project, the tool, the game, the experiment: nobody to impress and nobody to hand it to. Just the joy of it.</p></div>
</div>

Lispish runs on .NET 10 and .NET 11. You can use it from a REPL or write `.lsp` files. Most examples on
these pages run in your browser, so change the code and watch the result change. `:type` says what kind of value a
parameter takes.

```lisp
(defn square [(x :type Number)] (* x x))

(map square (list 1 2 3))
;=> (1 4 9)

(System.Console.WriteLine (System.String.Join ", " (list "a" "b" "c")))
;out> a, b, c
```

## Where to start

If you're new to Lisp, follow the [tutorial](learn.md). It gets Lispish running and teaches the basics by example.

If you know C#, start with [S-expressions for C# developers](csharp-s-expressions.md). There is also a page for
[Clojure](clojure.md) developers.

The [documentation home](docs.md) lists everything by topic.

## Coming from C#

You write code as lists, with the operator or function first: `(+ 1 2)` for `1 + 2`. A static .NET member is written
`Type.Member` or `Type:Member`. The colon is [more precise](dotnet.md#members). An instance member is written
`.Member`, with the object as its first argument.

```lisp
(System.Math.Max 3 7)
;=> 7

(.ToUpper "lispish")
;=> "LISPISH"
```

```compare csharp
Math.Max(a, b)
---
(System.Math.Max a b)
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
(def x 1)
===
x => x * 2
---
(fn [(x :type Integer)] (* x 2))
===
test ? a : b
---
(if test a b)
===
$"Hello {name}"
---
($ "Hello {name}")
```

The [reference](reference/index.md) lists every name in the language and what it does. For names written in Lispish it
shows the definition. For macros it also shows what a call expands to.
