// The theme is the system's unless one has been chosen with the button, which is remembered. The page applies what is
// remembered before its styles, by a script of its own in the head; this makes the button work.
const key = 'lispish-theme';

/** What the button does, given the theme chosen (or null) and whether the system's is dark. */
export function toggled(chosen, systemIsDark) {
    const system = systemIsDark ? 'dark' : 'light';
    const theme = (chosen ?? system) === 'dark' ? 'light' : 'dark';
    return { theme, stored: theme === system ? null : theme };
}

/** Says, to what draws with the theme, that it has changed. */
const changed = () => document.dispatchEvent(new CustomEvent('lispish-themechange'));

export function mountThemeToggle(button) {
    const root = document.documentElement;
    const system = matchMedia('(prefers-color-scheme: dark)');
    const label = () => {
        const next = toggled(root.dataset.theme ?? null, system.matches).theme;
        button.dataset.mode = next === 'dark' ? 'light' : 'dark'; // the icon shows what it is now
        button.setAttribute('aria-label', `Use the ${next} theme`);
    };

    button.addEventListener('click', () => {
        const { theme, stored } = toggled(root.dataset.theme ?? null, system.matches);
        if (stored) root.dataset.theme = theme;
        else delete root.dataset.theme;
        try {
            if (stored) localStorage.setItem(key, stored);
            else localStorage.removeItem(key);
        } catch {
            // Where nothing can be stored, the choice lasts as long as the page.
        }
        label();
        changed();
    });
    system.addEventListener('change', () => {
        label();
        changed();
    });
    label();
}
