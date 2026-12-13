/** Calls the function with true once something has been busy for a while, and with false when it no longer is. */
export function createSlowness(tell, after = 2000) {
    let timer = null;
    let busy = false;
    return next => {
        if (next === busy) return;
        busy = next;
        clearTimeout(timer);
        if (busy) timer = setTimeout(() => tell(true), after);
        else tell(false);
    };
}
