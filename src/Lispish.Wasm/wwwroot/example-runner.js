// When an example runs: when it appears or is reset, when asked to by the keyboard, and when its code has been edited and the typing pauses. The page is reached
// only through the view, so that this can be tested without one:
//   source()           the code as it is now
//   status(text)       what to say beside the buttons
//   stoppable(shown)   whether to offer Stop, which is only once something has taken a while
//   clear(), show(kind, text)  the output
import { Stopped } from './lispish-client.js';
import { createSlowness } from './slow.js';

export function createExampleRunner(runtime, view, { pause = 500, slow = 2000, now = () => performance.now() } = {}) {
    let state;
    let run = null; // the last run, kept so that what it left running is still heard from, and can be stopped
    let ran = null; // the code that the output is of
    let generation = 0; // goes up when what is being done is no longer wanted
    let busy = false;
    let waiting = null; // the pause after an edit
    let message = '';
    let began = null; // when the run being timed began, once the runtime is there to run it
    let touched = false; // whether anything has been run or edited
    let flush = () => {}; // shows what the run has so far, in place of what was shown

    let isSlow = false;
    const offerStop = createSlowness(shown => {
        isSlow = shown;
        if (shown) flush();
        view.stoppable(shown);
        say();
    }, slow);

    function say() {
        view.status(!busy ? message
            : state === 'loading' ? 'Loading the runtime (about 8 MB)…'
                : isSlow ? 'Running…' : '');
    }

    function setBusy(next, said = '') {
        busy = next;
        message = said;
        offerStop(busy && state !== 'loading');
        say();
    }

    // Ends what is being done, by ending the worker it is done in.
    function halt() {
        generation++;
        ran = null;
        run?.stop();
    }

    async function start(source, quiet = false) {
        const mine = ++generation;
        began = state === 'loading' ? null : now();
        run?.dispose();
        ran = source;
        // What the last run showed stays, whole, until this one has all of what replaces it, so that the output does not
        // flicker through the pieces. A run that takes a while is shown as it goes.
        let held = [];
        const replace = () => {
            if (!held) return;
            view.clear();
            for (const shown of held) view.show(...shown);
            held = null;
        };
        const clearStale = replace;
        flush = () => {
            if (run === current) replace();
        };
        const current = run = runtime.run(source, (kind, text, spans) => {
            if (run !== current) return;
            if (held) held.push([kind, text, spans]);
            else view.show(kind, text, spans);
        });
        setBusy(true);
        try {
            await current.done;
            if (generation !== mine) return;
            clearStale();
            setBusy(false, quiet || began === null ? '' : `Ran in ${Math.round(now() - began)} ms`);
        } catch (error) {
            if (generation !== mine) return;
            ran = null;
            if (error instanceof Stopped) setBusy(false, 'Stopped');
            else {
                clearStale();
                view.show('error', `Error: ${error.message}`);
                if (state === 'failed') view.show('error', 'Check your connection and reload the page.');
                setBusy(false);
            }
        }
    }

    // What an edit leads to: nothing while the code is unfinished, and otherwise a run of it.
    async function runEdited() {
        const source = view.source();
        if (source === ran) return;
        if (busy) halt();
        const mine = ++generation;
        // Busy while asking too: what an earlier run left going can hold up the answer, and Stop has to be offered.
        setBusy(true);
        let incomplete;
        try {
            incomplete = await runtime.isIncomplete(source);
        } catch {
            if (generation === mine) setBusy(false);
            return;
        }
        if (generation !== mine || view.source() !== source) return;
        if (incomplete) setBusy(false, 'Unfinished');
        else start(source);
    }

    runtime.subscribe(next => {
        const loaded = state === 'loading' && next !== 'loading';
        state = next;
        if (!busy) return;
        if (loaded) began = now();
        offerStop(state !== 'loading');
        say();
    });

    function runNow(quiet = false) {
        touched = true;
        clearTimeout(waiting);
        const source = view.source();
        if (busy) {
            if (source === ran) return;
            halt();
        }
        start(source, quiet);
    }

    return {
        appeared() {
            if (!touched) runNow(true);
        },
        edited() {
            touched = true;
            clearTimeout(waiting);
            waiting = setTimeout(runEdited, pause);
        },
        run: runNow,
        stop() {
            clearTimeout(waiting);
            halt();
            setBusy(false, 'Stopped');
        },
        /** For when the page has put the original code back. */
        reset() {
            if (busy) halt();
            view.clear();
            setBusy(false);
            ran = null;
            runNow();
        },
    };
}
