# REPL

Try anything. Definitions are kept until you press Reset or Stop, or leave the page. Code runs in your browser.

<div class="lispish-repl">
<p>The REPL needs JavaScript.</p>
</div>

- **Enter** evaluates input that is complete, and otherwise starts a new line. **Shift+Enter** always starts a new
  line, and **Ctrl+Enter** (**Cmd+Enter**) always evaluates.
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
- **Ctrl+]** adds the brackets that finish the forms open at the cursor, leaving those that the text after it closes
  already. The terminal REPL has it too.
- `(more)` shows the next page of a long list, `(in-module name)` moves into a module, and `(clear)` clears what is
  shown.
- **Format** lays the input out, breaking lines longer than 60 characters.
- **Stop** appears when code has run for two seconds, and ends it. The session is lost with it.

There are no packages, threads or web servers in the browser, and recursion that is not in tail position goes only
about 180 calls deep.
