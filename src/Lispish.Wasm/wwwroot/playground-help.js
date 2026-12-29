// The dialog that the help button opens, for either mode of the Playground.
import { coded } from './doc-card.js';
import { create } from './lispish-editor.js';
import { createDialog } from './playground-dialog.js';
import { keys } from './playground-keys.js';

// What is typed, and what it gives.
const example = [['(+ 1 2)', '3'], ['(def price 40)', 'price'], ['(+ price 2)', '42']];

// The example as the REPL would show it.
const session = highlight => create('pre', {}, ...example.flatMap(([typed, gives]) => [
    create('span', { class: 'lispish-prompt' }, '> '), coded(highlight, 'span', 'lispish-typed', typed), '\n',
    create('span', { class: 'lispish-value' }, gives), '\n',
]));

const replIntroduction = highlight => [
    create('p', {}, 'A REPL is a prompt where you try code one piece at a time. The letters stand for read, eval, print, loop: ' +
        'it reads what you type, evaluates it, prints the result and waits for more.'),
    session(highlight),
    create('p', {}, 'What you define stays for your next line, so you can build something up and test each part as you write it. ' +
        'To read about a function, type ', create('code', {}, '(doc map)'), '.'),
    create('p', {}, 'Reset starts a new session with nothing defined. Stop ends code that is still running, and you lose what ' +
        'you had defined. Reloading the page loses it too. The Playground mode is separate: what a program defines there isn’t ' +
        'known here.'),
    create('h3', {}, 'Keys'),
];

const titles = { playground: 'Keyboard shortcuts', repl: 'What is a REPL?' };

export function createHelp(runtime) {
    const dialog = createDialog('lispish-help');

    function open(mode) {
        const table = create('table', {}, create('tbody', {},
            ...keys[mode].map(([key, does]) => create('tr', {}, create('th', { scope: 'row' }, create('kbd', {}, key)), create('td', {}, does)))));
        dialog.open(titles[mode], ...mode === 'repl' ? replIntroduction(runtime.highlight) : [], table);
    }

    return { element: dialog.element, open };
}
