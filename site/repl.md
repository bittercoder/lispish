# REPL

Try anything. Definitions are kept until you press Reset or Stop, or leave the page. Code runs in your browser.

<div class="lispish-repl">
<p>The REPL needs JavaScript.</p>
</div>

- **Enter** evaluates input that is complete, and otherwise starts a new line. **Shift+Enter** always starts a new
  line, and **Ctrl+Enter** (**Cmd+Enter**) always evaluates.
- **Up** and **Down** recall earlier input, from the first and last lines of what you are typing.
- `(more)` shows the next page of a long list, `(in-module name)` moves into a module, and `(clear)` clears what is
  shown.
- **Stop** ends code that does not end by itself. The session is lost with it.

There are no packages, threads or web servers in the browser, and recursion that is not in tail position goes only
about 200 calls deep.
