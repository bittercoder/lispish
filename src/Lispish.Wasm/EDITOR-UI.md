# Names for the browser editor's popups

Use these names in issues, commits, docs and code.

## Signature panel

Below the cursor's line while the editor has the focus, about the call that the cursor is in. The suggestion list takes
its place while it is open, and Esc closes it until the cursor is in another call.

| Name | What it is | In the code |
|---|---|---|
| Signature panel | The box on the left | `.lispish-signature-panel`, `signature-panel.js` |
| Signature line | How the call at the cursor is written, at the bottom of the staircase | `.lispish-signature-line` |
| Current part | The part of the signature line being written | `.lispish-signature-current` |
| Part line | The signature line while the cursor is inside the brackets of a part, saying how the part is written | `.lispish-signature-line`, from a `PartGuide` |
| Signature hint | A note under the signature line: the values of a parameter that takes one of a set, how the current part is written, or what can be written in a class body | `.lispish-signature-hint` |
| Signature result | A note under the signature hint: what the call returns, or why that is unknown, and the types of a library function | `.lispish-signature-result` |
| Staircase | The signature line under those of the calls around it, outermost first | `.lispish-stairs`, `.lispish-context-row` |
| Elbow | The dotted line from a current part to the call that fills it | `.lispish-stair-lines` |
| Signature card | The doc card on the right, about the call chosen in the panel. It leaves out the card signature where the panel writes it, except for a type or a constraint | `.lispish-signature-card` |

## Completion popup

At the cursor, about the name being typed.

| Name | What it is | In the code |
|---|---|---|
| Suggestion list | The dropdown of names | `.lispish-suggestions` |
| Suggestion row | One entry in the list: the name and how it is written. The doc card says what it does | `.lispish-suggestions li` |
| Kind mark | The letter at the start of a row | `.lispish-kind-mark` |
| Doc card | The panel beside the list, about the chosen name | `.lispish-doc-card`, `doc-card.js` |
| Kind badge | The label at the top of the card, such as "macro", and its note | `.lispish-kind-badge` |
| Retired badge, advice | "obsolete" or "deprecated" at the top right of the card, and what to write instead under the title | `.lispish-retired-badge`, `.lispish-doc-card-advice` |
| Card title | The name and what it does, under the kind badge | `.lispish-doc-card-summary` |
| Card signature, details, card example, legend | The rest of the card, top to bottom | `.lispish-doc-card-*` |

## Problems and hover

In the Playground's program editor. The program is checked when typing pauses.

| Name | What it is | In the code |
|---|---|---|
| Problem mark | The wavy line under what is wrong, red for an error and olive or yellow for a warning. A name being typed is not marked as not defined while the suggestion list is open | `.lispish-problem-mark`, `code-check.js` |
| Hover card | The box over the line that the pointer is on, or under it where there is no room: the problems there, then what the name there is. It leaves out the name while the suggestion list is open, while the signature card is about the same name, or where a problem says how the name is called. F1 opens it at the cursor with all of it | `.lispish-hover-card` |
| Problem | One problem in the hover card, top to bottom: the rows below, then its place links and Apply fix buttons | `.lispish-problem` |
| Problem badge | "error" or "warning", and beside it the kind of problem | `.lispish-problem-head` |
| Problem headline | What is wrong, in one line | `.lispish-problem-headline` |
| Given and wanted | What was found and what was asked for, or whichever there is | `.lispish-problem dl` |
| Problem advice | What to do about it | `.lispish-problem-hint` |
| Place link | Another place that explains the problem, such as where a parameter is declared, with its line. Selects it in the program | `.lispish-problem-place` |
