// What the help button lists, for each mode.

export const keys = {
    playground: [
        ['Ctrl+Enter (Cmd+Enter)', 'Run'],
        ['F1', 'Show what is wrong at the cursor and what the name there is / Esc to close'],
        ['F8', 'Debug, or go to the next breakpoint'],
        ['F9', 'Set or clear a breakpoint on the cursor’s line'],
        ['F10', 'Step over'],
        ['F11', 'Step forward, into what is called'],
        ['Shift+F10', 'Step back'],
        ['Enter', 'New line'],
        ['Ctrl+Space', 'List names'],
        ['Tab / Esc', 'Take a suggestion / close the list'],
        ['Ctrl+]', 'Close the open brackets'],
    ],
    repl: [
        ['Enter', 'Run the form, or start a new line if it isn’t finished'],
        ['Shift+Enter', 'Start a new line'],
        ['Ctrl+Enter (Cmd+Enter)', 'Run now'],
        ['Up / Down', 'Recall earlier input'],
        ['Ctrl+Space', 'List names'],
        ['Tab / Esc', 'Take a suggestion / close the list'],
        ['Ctrl+]', 'Close the open brackets'],
    ],
};
