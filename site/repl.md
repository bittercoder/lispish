# REPL

Try anything. Definitions are kept until you press Reset or Stop, or leave the page. Code runs in your browser.

<div class="lispish-repl">
<p>The REPL needs JavaScript.</p>
</div>

- **Enter** evaluates input that is complete, and otherwise starts a new line. **Shift+Enter** always starts a new
  line, and **Ctrl+Enter** (**Cmd+Enter**) always evaluates.
- **Parinfer** is on by default, here and in the editable examples, and its box under the input turns it off (the page
  remembers). The closing brackets are put in for you from how the code is indented, as in
  [Parinfer's Smart Mode](parinfer.md), which the runtime does (so it starts once the
  runtime has loaded): type `(defn f (x)`, press **Shift+Enter** and
  the new line is indented inside the form. A line indented less than a form's opening bracket closes that form, and
  brackets typed at the end of a line are worked out again, so type them or leave them out. Indenting or dedenting a
  line takes the code inside it along. Enter, with Parinfer on,
  evaluates when the cursor is at the end of the input, and starts an indented line when it is in the middle of code.
- **Up** and **Down** recall earlier input, from the first and last lines of what you are typing.
- Suggestions for the name you are typing appear above the input, as in the terminal. **Up** and **Down** choose one,
  **Tab** takes it (so does **Enter**, once one is chosen) and **Esc** closes the list. **Ctrl+Space** shows the
  suggestions without a letter typed, so you can browse every name, each with its signature and what it does. A mark
  before each name says what it is (`ƒ` function, `m` macro, `s` special form, `v` value, `l` a name bound where you
  are, `:` keyword), and the documentation of the chosen one is shown beside or below the list. Suggestions include
  what the input itself defines, the parameters and `let` names around the cursor, keywords, and the static members of
  classes you have defined.
- While the cursor is inside a call, a line under the input shows how it is written, with the next argument marked
  (reverse video in the terminal, bold and underlined on the page). It covers functions, macros, special forms and the
  forms inside a `defclass`, `definterface` or `reify`, and it follows the cursor as you move it. Inside a class body
  it also lists the options and members that can be written there, and the menu offers them (`(method`,
  `(property`...) as soon as you press space after the name.
- Where a type is written, such as the type of a `property`, the return type of a `method` or the type in `(new ...)`,
  only types are suggested: the ones you have defined, `int`, `string` and the other C# names, and the namespaces to go
  on into. Start a call with `(` and suggestions are of everything again.
- The terminal REPL edits the whole input, over as many lines as it takes, as the page does: **Up** and **Down** move
  between its lines before they recall earlier input, and **Home** and **End** go to the start and end of a line.
  **Enter** starts a new line while the input is not finished, and otherwise evaluates it. Parinfer is on there too
  (set `LISPISH_PARINFER=off` to turn it off): the brackets that the forms you are typing need appear after the
  cursor, and typing one over them leaves it as it is. **Enter** then evaluates when the cursor is at the end of the
  input, and **Alt+Enter** or **Ctrl+J** starts an indented line wherever it is.
- **Ctrl+]** adds the brackets that finish the forms open at the cursor, leaving those that the text after it closes
  already. The terminal REPL has it too.
- When an error has a fix, **Apply fix** under it puts the corrected code in the input. In the terminal, `(fix)` runs
  it, and `(fix 2)` picks one of several. The code starts at the form that failed, so that what ran before it isn't run
  again.
- `(more)` shows the next page of a long list, `(in-module name)` moves into a module, and `(clear)` clears what is
  shown.
- **Format** lays the input out, breaking lines longer than 60 characters.
- **Stop** appears when code has run for two seconds, and ends it. The session is lost with it.

There are no packages, threads or web servers in the browser. Recursion that isn't in tail position goes only a
[couple of hundred calls deep at most](browser.md#stack-depth).
