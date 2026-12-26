# Native forms

A native form is a special form that a .NET program writes in C#. Unlike a function added with `Define`, it receives
code. It can bind names, evaluate a body more than once and choose what to evaluate. In Lispish itself you'd write a
[macro](macros.md) for this.

```csharp
using Lispish;

using var evaluator = new Evaluator();
evaluator.DefineForm(new NativeForm
{
    Signature = "(times (name count) body...)",
    Doc = "Evaluates the body count times, with name bound to 0, 1 and so on.",
    Example = "(times (i 3) (println i))",
    Parts =
    [
        FormPart.Group("loop", FormPart.Binds("name"), FormPart.Value("count")),
        FormPart.Code("body...")
    ],
    Run = (context, call) =>
    {
        var loop = call.Inside("loop");
        var count = loop["count"].As<IntValue>("Give a whole number, as in (times (i 3) ...).");
        for (var i = 0L; i < count.Value; i++)
        {
            var round = context.Child();
            round.Bind(loop["name"], new IntValue(i));
            round.EvalBody(call.All("body"));
        }

        return Step.Value(NilValue.Instance);
    }
});

evaluator.EvalAll("(times (i 3) (println i))"); // 0, 1, 2
```

A library can add forms with its functions, as an [extension](extensions.md).

## Parts

`Parts` describes what is written after the form's name. Lispish checks the code against them before `Run` is called,
so a missing part or a misspelled option is reported for you. Write `"name..."` for a part that repeats and `"[name]"`
for one that may be left out. `Signature` has to agree with the parts, or `DefineForm` throws.

| Part | What it is |
| --- | --- |
| `FormPart.Value` | evaluated once, before `Run` |
| `FormPart.Code` | code that `Run` evaluates when it chooses |
| `FormPart.Binds` | a name that the form binds |
| `FormPart.Defines` | a name that the form defines where the form is written, as `define` does. Editors list it as the `DefinitionKind` you give, which is a value unless you say otherwise |
| `FormPart.Data` | taken as written |
| `FormPart.Group` | a list made of other parts |
| `FormPart.Tuples` | a list that repeats other parts, such as `(a 1 b 2)` |
| `FormPart.Clause` | a list that starts with a word, such as `(then x)` |
| `FormPart.Option` | what follows a keyword, such as `:by 2` |

A `Value` is evaluated where the form is written. It doesn't see the names that the form binds.

In `Run`, `call["name"]` returns a part that was written once. `Find` returns `null` for one that was left out, and
`All` returns one that repeats. `Inside`, `FindInside` and `EachInside` do the same for groups and clauses. For tuples,
`EachInside` returns one item each time round.

Editing help reads the parts too. `Completer` and `SignatureHelper`, given your evaluator, offer the form's names and
clause words and mark the part at the cursor. `format-code` on your evaluator indents a part that repeats and is called
`body`. Set `IsBody` on a part to change that.

## Running code

`context.Eval` evaluates a part, and `context.EvalBody` evaluates several. `context.Child()` makes a scope for the
names you `Bind`.

`context.Tail` and `context.TailBody` return a `Step` that evaluates code in place of the form. Code there is in tail
position, so a function can recurse through it without limit.

`context.Call` calls a function, such as a `lambda` that was passed to the form in a `Value` part.

## Errors

`As<T>` returns a value as the type you ask for, such as `IntValue`. A value of another type is reported for you, with
your hint. `Error` reports anything else and needs a label and a hint:

```csharp
throw call["step"].Error("the step cannot be 0", "this is 0", "Give a step such as 1 or -1.");
```

An exception your C# doesn't expect is reported at the form. A program can catch it by its .NET type.

## Limits

- An `await` works in a `Value` part. In a `Code` part it's an error, even in an async function.
- A form's name has to be new to the evaluator. A program can still use it for a parameter, a local or a definition
  of its own. The name then means the program's binding.
- The `lispish` command, including `lispish check`, and its editor support don't load your native forms yet.
