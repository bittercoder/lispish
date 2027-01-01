# Editing at the REPL

The REPL helps you type: it closes brackets, suggests names and shows how a call is written. This works in the terminal
(`lispish repl`) and in the **REPL** mode of [Try It!](repl.md).

## Lines and brackets

**Enter** runs input that's finished, and otherwise starts a new line. [Parinfer](parinfer.md) adds the closing brackets
from your indentation. With Parinfer, **Enter** runs the input only when the cursor is at its end.

| To | Press |
|---|---|
| Start a new line anywhere, in the terminal | **Alt+Enter** or **Ctrl+J** |
| Start a new line anywhere, in the browser | **Shift+Enter** |
| Close the forms open at the cursor | **Ctrl+]** |
| Move between lines, then recall earlier input | **Up** and **Down** |
| Go to the start or end of a line | **Home** and **End** |

In the terminal, set `LISPISH_PARINFER=off` to turn Parinfer off. It's always on in the browser.

## Suggestions

Suggestions appear as you type a name. Choose with **Up** and **Down**, take one with **Tab** and close the list with
**Esc**. **Ctrl+Space** lists every name before you've typed a letter.

A mark before each name says what it is:

| Mark | Kind |
|---|---|
| `ƒ` | function |
| `m` | macro |
| `s` | special form |
| `v` | value |
| `l` | a name bound where you are |
| `:` | keyword |

The list also has the names your input defines, keywords and the static members of your classes. Where a type is
expected, such as in `(new ...)`, only types are suggested.

Where a type is known, suggestions come from it. You get a value's members after `(.`, its keys after `(:`, and the
cases of a union in `match`. Names that fit the parameter you're writing come first.

While the cursor is inside a call, a line shows how the call is written and marks the next argument.

## Commands

When an error has a fix, `(fix)` applies it in the terminal and runs the code again. Use `(fix 2)` to choose one of
several. In the browser, press **Apply fix** under the error, which puts the corrected code in the input.

`(more)` shows the next page of a long list. `(in-module name)` moves into a [module](modules.md). `(clear)` clears the
screen. In the terminal, `(exit)`, `(quit)` or **Ctrl+D** on an empty line leaves the REPL.
