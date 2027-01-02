# The Try It! page

[Try It!](repl.md) is a page that runs Lispish in your browser, where you can step through a program and see what it
does. Pick one of the examples or write your own, then press **▶ Run**.

**More examples…** opens a list of programs on topics such as data frames, actors, macros and calling .NET.

The page has two modes. **Playground** runs the whole program each time, starting fresh. **REPL** reads one form at a
time and keeps what you've defined, like [the REPL in a terminal](getting-started.md#chat-with-the-repl). The **?** button
lists the keys of the mode you're in.

Add `?mode=repl` or `?mode=playground` to the page's address to open it in that mode.

## Problems and hover

The page checks your program when you pause typing, before you run it. A wavy line marks each error and warning, such
as a misspelt name or an argument of the wrong type.

```lisp
(defn area [(width :type Integer)]
  (* width width))
(println (area 3))
```

If you change `3` to `"three"` on the Try It! page, `"three"` is marked. Point at it to read what's wrong.

Where there's a fix, press **Apply fix** to change the program. **Ctrl+Z** (**Cmd+Z** on a Mac) undoes it. Point at any
name to see what it is and how it's written. The description is left out while the list of suggestions is open, or when
help beside your cursor is already about that name.

From the keyboard, put the cursor on a mark or a name and press **F1**, which always includes the description. **Tab** reaches the **Apply fix** buttons, and
**Esc** goes back to your program.

These are the checks that [your editor](editor-warnings.md) makes, in **Playground** mode's program. The REPL has none.

## Stepping through a program

Click a line number to set a breakpoint, then press **Debug step by step**. The program runs to the end while the page
records each step. You then move through the recording, forwards or backwards, with the buttons or the slider.

Each step shows:

- the line that's next, and the variables there
- the *call stack*: the calls that are waiting for a result
- what a function that calls itself has still to work out, such as `(* 5 (* 4 (factorial 3)))`
- the value of each watch

A breakpoint doesn't pause the program. **To next breakpoint** moves to the next step on that line.

## Looking inside values

The **Variables** and **Watch** panels show each value on one line. Click a map, list, vector, set or record to open it
into its keys, items or fields.

Point at a row to see its buttons. The eye watches that part of the value, with an expression such as
`(get shop :name)`. An item of a set has no eye, because no expression gets it. Sorted .NET sets are the exception.

The arrows open the value in a popup. **Table** lists what's in it, with a column for each key when the items are maps.
Click a column heading to sort by it. **Pretty print** lays the value out as code over several lines.

To watch any other expression, type it in the **Watch** box and press **Enter**. The program is recorded again with it.

## Flows

When a program runs a [flow](flows.md), the debugger lists its nodes. Each step where an item enters a node shows the
item and the node's count. Click a node to set a breakpoint on it.

## Limits

- The first 2,000 steps are recorded. The program still runs to the end.
- A collection shows its first 200 items, and values nested more than 8 deep don't open.
- A lazy sequence shows the items that the program has produced. The debugger doesn't produce more.
- The only .NET objects that open are .NET's own collections and dates, times and time spans. A LINQ query or your own
  collection class doesn't open, because reading it would run code.
- Output is cut off after 100,000 characters.
- A watch that takes more than 10,000 evaluation steps shows that it takes too long to work out.
- A recorded run is stopped after 300,000 evaluation steps.
- An async function has no step for its return.
- [Breakpoints in your editor](debugging.md) pause a running program, which this page can't do.
