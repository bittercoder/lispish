/**
 * Passes output on until there has been too much of it, then says so once, as a 'truncated' message, and passes on no
 * more. Code that prints without end would otherwise bury the page in messages, and Stop could not be pressed.
 */
export function limitOutput(send, { characters = 100_000, messages = 5_000 } = {}) {
    let full = false;
    return (kind, text) => {
        if (full) return;
        if (messages > 0 && characters > 0) {
            messages--;
            send(kind, text.slice(0, characters));
            const fitted = text.length <= characters;
            characters -= text.length;
            if (fitted) return;
        }
        full = true;
        send('truncated', 'Output was cut off here, as there was too much of it.');
    };
}
