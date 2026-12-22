/**
 * Passes output on until there has been too much of it, then says so once, as a 'truncated' message, and passes on no
 * more. Code that prints without end would otherwise bury the page in messages, and Stop could not be pressed. Errors
 * are limited separately, so that how a run failed is still said after its output has been cut off.
 */
export function limitOutput(send, { characters = 100_000, messages = 5_000 } = {}) {
    let full = false;
    let errors = 10;
    let errorCharacters = 10_000;
    return (kind, text, spans) => {
        if (kind === 'error') {
            if (errors <= 0 || errorCharacters <= 0) return;
            errors--;
            send(kind, text.slice(0, errorCharacters), spans);
            errorCharacters -= text.length;
            return;
        }

        if (full) return;
        // A rich output is passed whole or not at all, and costs what its bundle does, which is in its extra.
        const rich = kind === 'rich';
        const cost = rich ? text.length + spans.length : text.length;
        if (messages > 0 && characters > 0 && (!rich || cost <= characters)) {
            messages--;
            send(kind, text.slice(0, characters), rich ? spans : undefined);
            const fitted = text.length <= characters;
            characters -= cost;
            if (fitted) return;
        }
        full = true;
        send('truncated', 'Output was cut off here, as there was too much of it.');
    };
}
