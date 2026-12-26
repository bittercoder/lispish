---
name: writing-comments
description: When to write a code comment in this repo and how to word it. Use BEFORE adding or changing any code, C# or .lsp, that would add, edit or keep a comment or XML doc comment - new classes, methods, forms, refactors, bug fixes and tests - even if the user didn't mention comments.
---

# Writing comments

Most code here should have no comments. Names, small methods and types should say what the code does.

This applies to code you add or change. Don't rewrite comments elsewhere unless you're asked to. Comments already in
the codebase are often in the style this skill replaces, so don't copy them.

## Before you write one

1. **Rename.** If a comment says what a method, variable or type is, put that in the name.
2. **Restructure.** If it says what a block does, extract a method. If it says what a value means in some state, give
   that state a type.
3. **Delete.** If it repeats the signature or the line below it, drop it.

What is left should be something the code can't say: why it is done this way, a constraint from outside (.NET, OTP,
Clojure), an ordering or threading hazard, or a result that would surprise a careful reader.

## Public API

Public types and members always have XML doc comments, for people embedding Lispish. Say what it does and what the
caller needs to know, such as what it returns, what it throws and whether it is thread safe. One or two sentences is
usually enough. Internal and private code follows the rules above, with no doc comment by default.

## Wording

Write plain statements to a developer who is reading the file for the first time. Name the thing you're talking about.

Then run the comments you wrote through the `humanizer:humanizer` skill, if it is available. It is a general prose
tool, so also check for these habits of this codebase yourself:

| Habit | Instead of | Write |
|---|---|---|
| Clauses chained through "which is where" or "what ... is what" | Names are read where the macro is called, which is where the aliases and the types that are meant are. | Rename `scope` to `callerScope`, and write nothing. |
| "One" or "it" where a noun belongs | The cast or as that the code is a form of, if it is one. | Nothing: `ConversionOf(code)` says it. |
| Code that talks or acts like a person | Gives way to a signal that has ended the process. | Rename `CheckDoom` to `ThrowIfExitSignalled`. |
| Literary phrasing | A form that is never anyone's but the language's. | Base class for built-in forms that need the evaluator itself. |
| Explaining the design at length above a type | It is nested here so that nothing else can: what a context holds is private to it. | Nested in `EvalContext` so it can read the private fields. |

## Example

Before:

```csharp
// While it waits for the function of a call in tail position, the state is the call.
progress.State = call;

// A call of an async function in tail position needs no task: its body can be run here.
private static Wait Operand(...)
```

After:

```csharp
progress.State = new TailCall(call);

private static Wait WaitForOperand(...)

// An async function called in tail position runs in place, so no task is created for it.
private sealed record TailCall(List Call);
```
