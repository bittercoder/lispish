# Names for the browser editor's popups

Use these names in issues, commits, docs and code.

## Signature panel

Under the editor, about the call that the cursor is in.

| Name | What it is | In the code |
|---|---|---|
| Signature line | How the call is written | `.lispish-signature-line` |
| Current part | The part of the signature line being written | `.lispish-signature-current` |
| Signature hint | A note under the signature line, shown for some calls | `.lispish-signature-hint` |
| Signature examples | Calls that use the form | `.lispish-signature-examples` |

## Completion popup

At the cursor, about the name being typed.

| Name | What it is | In the code |
|---|---|---|
| Suggestion list | The dropdown of names | `.lispish-suggestions` |
| Suggestion row | One entry in the list | `.lispish-suggestions li` |
| Kind mark | The letter at the start of a row | `.lispish-kind-mark` |
| Doc card | The panel beside the list, about the chosen name | `.lispish-doc-card`, `doc-card.js` |
| Kind badge | The label at the top of the card, such as "macro", and its note | `.lispish-kind-badge` |
| Card signature, summary, details, card example, legend | The card's sections, top to bottom | `.lispish-doc-card-*` |
