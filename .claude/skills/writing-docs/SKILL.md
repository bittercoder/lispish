---
name: writing-docs
description: Writing style, first-time-reader, fact-checking and page structure rules for this repo's documentation. Use whenever documentation is added or updated, including any new or changed page in site/, site/nav.txt, or documentation prose in README.md, and also when a feature, fix or behaviour change means the docs need to change, even if the user didn't mention docs.
---

# Writing the language docs

How to write the pages in `site/`, and the documentation in `README.md`.

| You are | Do this |
|---|---|
| Adding a page | Find [its home](#one-home-for-each-topic) first, write it, then run through [Before you commit](#before-you-commit) |
| Adding to or changing part of a page | Apply these rules to the text you touch, and [check its facts](#checking-facts) |
| Rewriting a page | Follow [Rewriting an existing page](#rewriting-an-existing-page) |

The model is the [Gleam language tour](https://tour.gleam.run/table-of-contents/): short lessons that teach one
thing each. A page is a lesson, not a specification. A specification records every rule for someone who already knows
what the feature is for. A lesson takes someone who doesn't, one step at a time. The mechanics of a page (headings, fences, `nav.txt`, the `;=>` checks) are in the
[README](../../../README.md#writing-pages).

This guide covers the pages in `site/`, including reference pages such as `flow-spec.md`. The marketing copy on
`index.md` has its own voice, but its claims still have to be [accurate](#checking-facts).

Don't write the current version as a number, and don't name one that isn't released. Write `{{series}}`,
`{{version}}` or `{{next}}`, as the [releasing skill](../releasing/SKILL.md#version-tokens) says.

## The reader

A programmer who knows C#, is reading in order to write code, and may not know Lisp. English may be their second
language. They skim, so each paragraph has to make sense when read alone.

Assume it's their first visit. They arrived from a search, they haven't read the other pages, and they don't know our
words for things. You know the feature well, so what feels obvious or repetitive to you is often the part they need.

## The shape of a page

1. **Give the problem.** Say what goes wrong, or what is awkward, without the feature.
2. **Name the feature and define it** in plain words.
3. **Show one complete example** that solves that problem, including what it prints or the error it causes.
4. **Connect the parts of the example.**
5. **Give the other rules,** one at a time, each with a few words or a line of code showing when it matters.
6. **Stop.** No summary and no closing remark. A link to the next thing is fine.

The problem can be two sentences, but don't skip it:

> `Integer` allows `-4` and `7`, but an egg carton holds neither. A *constraint* adds a rule to a type:
> `(Integer :min 6)` is an integer that is at least 6.

Skip the problem only when every programmer already has it, such as adding to a list. The tour opens that way: "Lists
are ordered collections of values."

## Teach, don't specify

These are the habits that make a page read like a specification.

### Motivate before syntax

Before:

> A constraint narrows a type, as `:min` narrows `Integer`. `defconstraint` declares your own, which is written and
> reported like a built-in one.

After:

> An `Integer` can be any whole number, including ones that make no sense in your program. A *constraint* adds a rule.
> `(Integer :min 6)` accepts 6 or more. You can also write your own rules with `defconstraint`.

The first version defines one unknown term with another ("narrows"), explains by analogy to a form the reader hasn't
met, and packs two facts about "your own" into "written and reported like".

### Connect the parts of an example

An example with a new form has wiring the reader can't see. Say it in sentences:

- which name in the definition becomes which word at the use site (`multiple-of` is written `:multiple-of`)
- which value fills which parameter (the `6` after `:multiple-of` is `n`)
- where a piece of text you wrote turns up, such as a message inside an error
- why a piece has an unusual form, such as a message written as the end of a sentence

This isn't narrating each line. Leave out what reads the same as ordinary code.

### Give each rule its own place

A rule the reader needs doesn't go in a table cell, a parenthesis or a last paragraph of leftovers. Give it a sentence,
and a heading if someone would search for it. Say what happens when they get it wrong.

### Separate the times things happen

"Before the program runs" can mean editor completion, a warning as you type, `lispish check`, or a check just before a
form runs. Name the one you mean. Say what the reader sees in each, and what happens when a check can't be made early.

### Don't compress to fit

The length limits below are met by cutting topics or splitting pages, never by removing the words that connect one idea
to the next.

## Section overview pages

The first page of a section, such as `language.md`, is a guide to the section, not a list of links. A newcomer should
leave it knowing what to read first.

- Say who the section is for and what they'll be able to do.
- Give a reading order: what they need on day one, and what can wait.
- For each group, say what problem its pages solve, in everyday words, before or beside the links. "Records group named
  values" helps more than a row of page names.
- Cover every group the navigation shows for the section. Compare with `site/nav.txt`.
- Don't open with an advanced feature. An example is optional: if there is one, it shows what most readers will write
  first, and it isn't printed twice.
- A short overview is fine, but not a telegraphic one. "A file with names of its own" needs a sentence on why you'd
  want that.

## Length and splitting

Our pages can be longer than a tour lesson, because the site lists each page's `##` headings in a navigation on the
right. Readers use it to jump around a page. It stops being useful when the list is long.

| | Aim for | Limit |
|---|---|---|
| Words on a page, without code | 100 to 600 | 1,000 |
| `##` sections on a page | 3 to 5 | 5 |
| Words under one `##` heading | 100 to 250 | 400 |
| Words in a sentence | about 16 | rarely over 27 |
| Sentences in a paragraph | 1 to 3 | 3 |

A short page can have fewer than three sections, or none. The limits apply to old pages too. When you rewrite or add a
section to a page that's over one, split it. For a smaller edit, make the edit and tell the user the page is over.

### Splitting a long page

Work from the top of this list, and stop when the page is within the limits.

1. **Cut.** Remove repetition, and anything [another page owns](#one-home-for-each-topic). Link to that page.
2. **Group.** Put related `##` sections under one broader `##`, and make them `###` headings. Only `##` headings appear
   in the right navigation.
3. **Split the page.** Move a whole topic to a new page in the same chapter.

Split by what the reader is trying to do:

| Page | Holds |
|---|---|
| Basics | What it is, the first example, the common forms |
| Going further | One page for each larger feature, such as choosing between channels |
| Using it with something else | How it works with processes, async code or .NET |
| Lookup | Options and limits. The generated reference lists the functions |

Each new page has to stand alone. Give it a first sentence that says what it's about, define or link the terms it uses,
and repeat the definitions its examples need. Name it for its topic ("Choosing between channels"), not "Channels,
part 2".

Don't use `###` to hide a long page. Grouping doesn't reduce the word count.

After a split:

- Add each new page to `site/nav.txt`, in reading order. If it starts a new topic, check whether its section's card in
  `site/docs.md` should name it.
- Keep the first page's file name, so that links to it still work.
- Search the whole repository for links to the headings you moved, and update them.
- Run `pnpm test`. A broken link or anchor on the site fails it.

## One home for each topic

Explain each topic on one page. Elsewhere, link to it.

Before you write a section, search `site/` for the topic. If another page owns it, add to that page or link to it. When
you split a page, check the pieces against the neighbouring chapters as well as against each other.

- A feature that joins two topics gets a page only if neither topic can hold it. Name the page for the task:
  "Connecting channels and mailboxes", not "Channels and processes", which sounds like a second page on processes.
- Put a recipe with the thing it teaches. A supervised pool of workers belongs with supervisors.
- When a reader has to choose between two features, say which to use in one place and link there from both.
- Don't list functions by hand. The generated reference already does, so link to it.

## Rules for sentences

### One idea to a sentence

Don't keep a sentence going with ", and", ", so that" or ", which is". End it and start another.

Before:

> `(chan)` makes a channel with no buffer, so a put waits for a take, and the value is handed over directly.

After:

> `(chan)` makes a channel with no buffer. A put waits until something takes the value.

### Start with the subject, then say what it does

Readers should meet the thing first. Don't make them hold a condition or a comparison before they know what it applies
to.

Before:

> For the flow it follows the name, and for a node it goes between the id and the descriptor, as a docstring follows a
> function's name.

After:

> A flow's docstring goes after its name. A node's docstring goes between its id and its descriptor.

### Use the usual word

| Instead of | Write |
|---|---|
| gives (for a result) | returns |
| says whether it did | returns `true` if it did |
| is true of `nil` | returns `true` for `nil` |
| asks whether | checks whether, or tests whether |
| answering false | returning `false` |
| for ever | forever, or cut it |
| comes to, stands for, amounts to | is, or means |
| raises, fails with (for an exception) | throws |

### Give the rule directly

Write what happens. Don't phrase a rule as a riddle or leave the reader to work out what "it" is.

Before:

> `(promise-chan)` is the value, if it is the first. Every take gives it, for ever, and later puts are forgotten.

After:

> `(promise-chan)` holds one value: the first one put on it. Every take returns that value, and later puts are ignored.

### Let people and code act

Code evaluates, returns, throws, waits. The reader writes, calls, passes. Forms don't ask, know or want things.

Before:

> `nil?` asks whether a value is `nil`, and nothing else is.

After:

> `nil?` returns `true` only for `nil`.

### Say "you", and use contractions

Address the reader as "you". Use "we" only for what a page is about to do ("We'll see why below"), and not often. Write
"don't", "isn't" and "it's" as you would when talking. Use the present tense.

### State what is, without the contrast

Don't set up a wrong idea to knock it down.

Before:

> Both wait without blocking the thread, so they are used where `await` is.

After:

> Neither blocks the thread. You can use them wherever you can use `await`.

A contrast is worth keeping when the reader really would assume the other thing, as a C# or Common Lisp programmer
might:

> Unlike Common Lisp, `nil` is not the same as the empty list `()`.

### Don't sell, and don't decorate

- No closing lines that repeat the paragraph ("so that nothing is missed", "and that's all there is to it").
- No "powerful", "simply", "just", "robust", "seamless", "crucial" or "under the hood".
- No sayings or metaphors where a plain statement works.
- No groups of three made up to sound complete. List what there is.
- No dashes joining clauses. Use a full stop, comma or colon.
- No sentences about the page itself ("this section describes"). A pointer such as "a runnable program is in
  `examples/unions`" is fine.

An exclamation mark is allowed for a real trap, at most once on a page. The tour does this: "Dicts are unordered!"

### Use one name for one thing

Pick the term and repeat it. Don't alternate "put", "send" and "push" for variety. `send` belongs to mailboxes and
`>!` puts on a channel.

## Introducing terms

Put the term in italics or bold where you define it, once, and define it in the same sentence.

> A guard is an expression that must evaluate to `True` for the pattern to match.

Don't use a term before its page, unless you link to where it's defined. Compare with what the reader knows in one short
clause: "like a C# `record`", "as in Erlang". Don't build the explanation on the comparison, and don't compare with
something on the same page that the reader has only just met.

Words such as *narrow*, *refine*, *wire*, *surface* and *lower* are ours. Write what happens instead: "accepts fewer
values", "shows it when you hover".

## Examples and the prose around them

- One example shows one idea. Add a second example instead of packing more into the first.
- Use small concrete names: `book`, `square`, `withdraw`. Avoid `foo`.
- Each `lisp` fence runs alone, so repeat the definitions it needs.
- Let `;=>`, `;out>` and `;error>` show results. Don't repeat a result in prose.
- Comment the line that needs it: `; Without the pipe operator`. Explanations longer than a line go in the prose.
- Put the text that introduces an example before it. The site sets the two side by side.
- Don't narrate the code line by line. Say what the reader should notice.

Inviting the reader to change something works well, since our examples run:

> Try commenting out patterns or adding new redundant ones, and see what problems the compiler reports.

Use it where there is something to see, not on every page.

## Comparing languages

Show two languages side by side, never one block above the other. Use a `compare` fence, with the other language on the
left and Lispish on the right:

````markdown
```compare csharp
var total = price * 3;
---
(def total (* price 3))
===
x => x * 2
---
(fn [x] (* x 2))
```
````

- A line of `---` splits the two sides of a row, and a line of `===` starts the next row. Put one idea in each row, so
  that the two sides line up.
- The fence takes `csharp` or `clojure`. For another language, add it to the site builder first.
- Give results with `;=>`, `;out>` or `;error>` on the Lispish side. The tests run a row that has one, on its own, so it
  has to define what it uses.
- Check the other side against that language's documentation. Nothing runs it.
- A `compare` block can't be edited or run by the reader. If there's something worth trying, add a `lisp` example after
  it that shows more, not the same code again.

This is for comparing languages. C# that calls into Lispish, or hosts it, is ordinary code and uses a `csharp` fence.

## Forms, lists and tables

- For several forms that each do one thing, give each its own short paragraph that starts with the form:
  "`filter` makes a new list containing only the elements for which a function returns true."
- Use a list for parallel items the reader may look up, such as two variants or a set of limits.
- Use a table to compare options on the same points. Keep cells short. A cell with two sentences belongs in prose.
- Introduce a table with a sentence saying what it lists. Each column has to make sense to a newcomer: for a list of
  options, say what each one measures and what it accepts.
- Headings are sentence case and name the topic: "Buffers", "Catching". Don't write "Why a function is not enough" when
  "Macros and functions" will do.

## Warnings and limits

State the limit, then what to do. Include the exact numbers and error messages.

> External functions are useful but should be used sparingly. Prefer to write Gleam code where possible.

Give a recommendation when there is one ("Use `:else` for the last test"). The reader wants to know which to pick.

## Checking facts

Every statement on a page has to be true of the current code. Check new pages and rewrites alike. Old text isn't
evidence: it may be wrong, out of date or never have been true.

### 1. List the claims

Go through the page and pick out everything a reader could rely on:

- what a form does, takes and returns
- errors and their messages
- defaults, limits, sizes and speeds
- version, platform and browser requirements
- comparisons with C#, Clojure, Common Lisp or Erlang
- advice that assumes a feature exists

### 2. Check each one

Use the strongest source you can:

1. **Run it.** Put the behaviour in a `lisp` example with `;=>`, `;out>` or `;error>`, so that `pnpm test` keeps checking
   it. For an example that can't run in the tests, run it yourself.
2. **Read the code.** Find the implementation. A docstring or comment can be out of date too.
3. **Read the tests.** They show which behaviour is intended.
4. **For another language or library,** read its official documentation.

Another page of ours is not a source. If two pages disagree, check the code and fix both.

Claims that are easy to get wrong:

- **Where something works.** Try it at the top level, inside a function and inside a process.
- **When something happens,** such as "before any code runs". Test it from inside a function too.
- **Concurrency.** Processes run on more than one thread. Don't rely on the order or isolation you saw in one run.
- **Every name on the page.** Search the source for each function and form you mention.
- **What a language lacks.** "Lispish has no X" goes stale when X is added. Check it on every "coming from" page.
- **`no-run` examples.** Nothing checks them, so run each one by hand, including loading any package it needs.

Don't put a map with two or more keys in a `;=>` line: its printed order can differ between runs. Editor warnings can't
be checked with `;error>`, so run them through the language server. Give a probe script a timeout, because a hang is
itself a finding.

Check what the tests don't:

- Run `csharp` fences in a scratch project, and `sh` and `curl` examples in a shell. Try setup commands with each SDK
  version the page names. A `csharp` example run as a file-based app needs `#:property PublishAot=false`, or the evaluator
  throws.
- Run code that's only shown, such as a test double that nothing calls.
- For an error, check the printed message and what `catch` receives. `;error>` checks only the first, and they differ
  for .NET exceptions. An `;error>` line has to be the last thing in its fence.
- Measure a limit or a speed in more than one shape of code before you quote a number. For the browser, publish
  `src/Lispish.Wasm` and measure there.

An example must not depend on timing. Wait for the state you're about to show, not for a state that usually goes with
it.

### 3. Act on the result

| What you found | What to do |
|---|---|
| It's true | Keep it. |
| It's wrong or out of date | Correct it. |
| It's unclear | Find out what it means, then say that plainly. |
| Nothing supports it | Remove it. |
| The code looks wrong, and the page describes what was intended | Report the bug. Don't write it up as a feature. |

Don't soften a claim you couldn't check with "usually" or "may". Check it or remove it. The same goes for numbers: give
one only if the code sets it or you measured it.

Removing a claim is better than guessing. Never fill the gap with a new claim you haven't checked.

### 4. Report what changed

In the commit message or pull request, list the claims you corrected or removed, and why. Someone who knows the intent
can then put back anything that should have stayed.

## Rewriting an existing page

1. [Check the facts](#checking-facts).
2. Fix the [length and structure](#length-and-splitting).
3. Rewrite the sentences.

Plain writing must not lose information. Keep every limit, error, exception, version requirement and difference from
C# that you've confirmed.

Run `pnpm test` afterwards, because examples and links are checked.

## A worked example

Before, from `channels.md`:

> A channel carries values between tasks and [processes](processes.md), as in Clojure's core.async. A producer puts
> values on it and a consumer takes them off, and the channel decides who waits. Several processes can put and take on
> one channel, and it is a value that can be sent to a process or captured by one.
>
> `(chan)` makes a channel with no buffer, so a put waits for a take, and the value is handed over directly. `(<! ch)`
> takes a value and `(>! ch value)` puts one. Both wait without blocking the thread, so they are used where
> [`await`](async.md) is: in `defn-async`, `fn-async`, a `go` block or a process.

After:

> A channel passes values between tasks and [processes](processes.md), like a channel in Clojure's core.async. One side
> puts values on the channel and the other takes them off.
>
> `(chan)` creates a channel. `(>! ch value)` puts a value on it and `(<! ch)` takes one. A channel made this way has no
> buffer, so a put waits until something takes the value.
>
> `>!` and `<!` wait without blocking the thread. You can use them wherever you can use [`await`](async.md): at the top
> level, and in `defn-async`, `fn-async` or a `go` block. Inside an `fn` they're an error.
>
> Several tasks and processes can share one channel. A channel is a value, so you can pass it to a function or capture
> it.

The rewrite is about the same length. Each paragraph now holds one idea, and "the channel decides who waits" is gone
because the next paragraph says who waits.

A first draft of this rewrite said "You can use `>!` and `<!` wherever you can use `await`". When it was run, `<!`
failed at the top level although `await` worked there. That was a bug in the code, and fixing it made the sentence true.
Running your own claims finds bugs as well as mistakes, which is why [checking facts](#checking-facts) covers them.

## The cold read

Accuracy checks and sentence rules don't tell you whether a newcomer can follow the page. Do this last, for every new or
rewritten page or section.

1. Run the `humanizer:humanizer` skill over the prose, if it's installed.
2. Read the page from the top as the [reader](#the-reader). Where you can, give it to a fresh agent that has not seen the
   code or this change, with only the page, and ask:
   - What is this for, and when would I use it?
   - Which sentences did you have to read twice?
   - Which words were used before they were explained?
   - In the example, what is connected to what?
   - Write a second, different use of the feature.
3. Fix what it got wrong or couldn't answer. Then recheck the facts you changed.

## Where not to copy the tour

The tour joins sentences with commas ("Gleam doesn't have loops, instead iteration is done through recursion") and
leans on the passive ("A value can be assigned"). Write two sentences, and say "you can assign".

## Before you commit

- [ ] Every claim has been checked against a run, the code or an official source.
- [ ] Unclear and unsupported statements are fixed or gone, and listed in the commit message.
- [ ] The page is within 1,000 words and 5 `##` sections.
- [ ] The page gives the problem before the syntax.
- [ ] The parts of each new form are connected in words.
- [ ] No rule is hidden in a table cell or a closing paragraph.
- [ ] Someone who hasn't seen the feature has read it, as [the cold read](#the-cold-read) describes.
- [ ] An example appears early, and it runs.
- [ ] No paragraph is over three sentences.
- [ ] Every ", and", ", so" and ", which" has been checked for a full stop.
- [ ] Results are "returned" and exceptions "thrown".
- [ ] The page ends on information.
- [ ] Read aloud, it sounds like someone explaining to a colleague.
