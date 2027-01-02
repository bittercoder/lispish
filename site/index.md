# Lispish

<div class="hero">
<i data-logo="hero"></i>
<p class="headline">Be sensible at work.<br>Be <em>Lispish</em> at home.</p>
<p class="lede">Lispish is a Lisp-derived language on the .NET runtime, designed to make working with existing .NET libraries productive and enjoyable. It isn't meant for production. It's a fun alternative for your personal projects, on a reliable runtime and ecosystem you may already know from C#.</p>
<p class="cta"><a class="button" href="docs.html">Get started</a> <a class="button outline" href="repl.html">Try it in your browser</a></p>
</div>
<div class="carousel" role="region" aria-roledescription="carousel" aria-label="What's in Lispish">
<div class="carousel-controls">
<button type="button" class="iconbtn carousel-play" aria-label="Pause the cards"><svg class="pause" viewBox="0 0 24 24" aria-hidden="true"><path d="M9 6v12M15 6v12"/></svg><svg class="play" viewBox="0 0 24 24" aria-hidden="true"><path d="M8 5l11 7-11 7z"/></svg></button>
<button type="button" class="iconbtn carousel-prev" aria-label="Previous card"><svg viewBox="0 0 24 24" aria-hidden="true"><path d="m15 5-7 7 7 7"/></svg></button>
<button type="button" class="iconbtn carousel-next" aria-label="Next card"><svg viewBox="0 0 24 24" aria-hidden="true"><path d="m9 5 7 7-7 7"/></svg></button>
</div>
<ul class="courses">
<li><h3><a href="macros.html">Expressive macros</a></h3><p>Bend the language to the shape of your problem, not the other way round.</p></li>
<li><h3><a href="types.html">Types, out of the box</a></h3><p>Strict mode is on from the start. Your editor points out wrong types, and places where it can't tell, before you run a thing.</p></li>
<li><h3><a href="dotnet-overview.html">.NET, no wrappers</a></h3><p>Call .NET types without declaring anything. Define classes C# can use, add NuGet packages, or embed Lispish in a C# program.</p></li>
<li><h3><a href="concurrency.html">Concurrency to spare</a></h3><p>Async, Erlang-like processes and supervisors, channels, flows, atoms, agents and transactions.</p></li>
<li><h3><a href="data-frames.html">Tables that behave</a></h3><p>Data frames have typed columns, and <code>map</code>, <code>filter</code> and <code>count</code> work on their rows. Read CSV, group, join and chart.</p></li>
<li><h3><a href="error-messages.html">Errors that teach</a></h3><p>Messages that say what went wrong, where, and often what to try.</p></li>
<li><h3><a href="editor-setup.html">At home in your editor</a></h3><p>A VS Code extension with completion, rename and quick fixes, and a debugger with breakpoints and stepping.</p></li>
<li><h3><a href="repl.html">Nothing to install</a></h3><p>Try it in your browser, then step through a run, forwards or backwards.</p></li>
<li><h3><a href="language.html">Syntactic sugar</a></h3><p>So much of it. Your dentist has been warned.</p></li>
</ul>
</div>
<div class="honest">
<div><h3>Use C# for work.</h3><p>If other people will maintain or extend it, write C#. It is a wonderful language and your colleagues will thank you.</p></div>
<div><h3>Use Lispish for your own projects.</h3><p>Lispish is a fun language for building that side project, tool or game you've been putting off. It runs on .NET, a runtime you may already know, so your project can run anywhere .NET does.</p></div>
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
