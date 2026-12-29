# Names for the browser editor's popups

Use these names in issues, commits, docs and code.

## Signature panel

Below the cursor's line while the editor has the focus, about the call that the cursor is in. The suggestion list takes
its place while it is open, and Esc closes it until the cursor is in another call.

| Name | What it is | In the code |
|---|---|---|
| Signature panel | The box on the left | `.lispish-signature-panel`, `signature-panel.js` |
| Signature line | How the call is written | `.lispish-signature-line` |
| Current part | The part of the signature line being written | `.lispish-signature-current` |
| Signature hint | A note under the signature line, shown for some calls | `.lispish-signature-hint` |
| Context | The signature lines of the calls around this one, innermost first | `.lispish-context` |
| Signature card | The doc card on the right, about the call chosen in the panel | `.lispish-signature-card` |

## Completion popup

At the cursor, about the name being typed.

| Name | What it is | In the code |
|---|---|---|
| Suggestion list | The dropdown of names | `.lispish-suggestions` |
| Suggestion row | One entry in the list | `.lispish-suggestions li` |
| Kind mark | The letter at the start of a row | `.lispish-kind-mark` |
| Doc card | The panel beside the list, about the chosen name | `.lispish-doc-card`, `doc-card.js` |
| Kind badge | The label at the top of the card, such as "macro", and its note | `.lispish-kind-badge` |
| Card title | The name and what it does, under the kind badge | `.lispish-doc-card-summary` |
| Card signature, details, card example, legend | The rest of the card, top to bottom | `.lispish-doc-card-*` |
