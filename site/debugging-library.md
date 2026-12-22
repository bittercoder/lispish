# Debugging the standard library

Much of Lispish is written in Lispish, in the files of `lib/core` and in the libraries that `require` loads from `lib`.
These are built into the assembly, and the [debugger](debugging.md) can stop in them like your own code.

A breakpoint in a library file always stops. Stepping goes around library code unless you set `stepIntoCore`. So
*step in* on a call to `map` goes to your next line, or into your function that `map` calls.

```json
{
  "type": "lispish",
  "request": "launch",
  "name": "Run, showing the library from the checkout",
  "program": "${file}",
  "lispishSourceRoot": "/path/to/lispish/src/Lispish",
  "stepIntoCore": true
}
```

Library frames are shown dimmed. The library is loaded before the debugger starts, so you can't stop while it loads.
Breakpoints stop when your program calls its functions.

## Where the code is shown from

With no settings, the editor opens the embedded text as a read-only document with a name like
`lispish-embedded:/core/lists.lsp`. It's always the text that is running. To set a breakpoint in one, open it from a
stack frame.

With `lispishSourceRoot` set to the `src/Lispish` folder of a checkout, the adapter shows the real file, such as
`src/Lispish/lib/core/lists.lsp`. You can open it any time, and your breakpoints are kept.

The adapter only uses a checkout file if its text matches the embedded copy. If you've edited it, you see the embedded
copy and a message says so. Rebuild to run your changes.
