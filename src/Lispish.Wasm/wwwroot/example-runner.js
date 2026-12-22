// When an example runs: when it appears or is reset, when asked to by the keyboard, and when its code has been edited and the typing
// pauses, which is for a moment only. A run that is going when the code is edited is waited for, and only the last edit
// is then run, so that typing does not run code that is out of date; but a run that has gone on for a second is ended, as
// ending it costs the runtime. The page is reached
// only through the view, so that this can be tested without one:
//   source()           the code as it is now
//   status(text)       what to say beside the buttons
//   stoppable(shown)   whether to offer Stop, which is only once something has taken a while
//   clear(), show(kind, text)  the output
import { Stopped } from './lispish-client.js';
import { createSlowness } from './slow.js';

export function createExampleRunner(
    runtime, view, { pause = 30, patience = 1000, slow = 2000, steps = 300_000, now = () => performance.now() } = {}) {
    let state;
    let run = null; // the last run, kept so that what it left running is still heard from, and can be stopped
    let ran = null; // the code that the output is of
    let generation = 0; // goes up when what is being done is no longer wanted
    let busy = false;
    let waiting = null; // the pause after an edit
    let queued = false; // whether an edit is waiting for the run that is going to end
    let impatient = null; // how long it waits
    let queuedSource = null; // the code that is known to be finished, and is waiting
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
            : state === 'loading' ? 'Loading the runtime (about 10 MB)…'
                : isSlow ? 'Running…' : '');
    }

    function setBusy(next, said = '') {
        busy = next;
        message = said;
        offerStop(busy && state !== 'loading');
        say();
        if (!busy && queued) {
            queued = false;
            clearTimeout(impatient);
            runEdited();
        }
    }

    // Ends what is being done, by ending the worker it is done in.
    function halt() {
        generation++;
        ran = null;
        run?.stop();
    }

    // Code that is run as it is typed is limited in the steps it takes, as it may be that of a loop that is not yet finished.
    async function start(source, quiet = false, limit = 0) {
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
        }, limit);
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

    // What an edit leads to: nothing while the code is unfinished, and otherwise a run of it, once a run that is going
    // has ended or has gone on for too long.
    async function runEdited(force = false) {
        const source = view.source();
        if (source === ran) return;
        const before = generation;
        let incomplete;
        try {
            incomplete = await runtime.isIncomplete(source);
        } catch {
            return;
        }
        if (generation !== before || view.source() !== source) return;
        if (incomplete) {
            if (!busy) setBusy(false, 'Unfinished: Ctrl+] closes it');
        } else if (!busy) {
            start(source, false, steps);
        } else if (force) {
            halt();
            start(source, false, steps);
        } else {
            queued = true;
            queuedSource = source;
            clearTimeout(impatient);
            impatient = setTimeout(() => {
                queued = false;
                if (!busy) return;
                // The code has not changed since it was asked about, or it is asked about again.
                if (view.source() === queuedSource) {
                    halt();
                    start(queuedSource, false, steps);
                } else runEdited(true);
            }, patience);
        }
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
        clearTimeout(impatient);
        queued = false;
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
            clearTimeout(impatient);
            queued = false;
            halt();
            setBusy(false, 'Stopped');
        },
        /** For when the page has put the original code back. */
        reset() {
            clearTimeout(waiting);
            clearTimeout(impatient);
            queued = false;
            if (busy) halt();
            view.clear();
            setBusy(false);
            ran = null;
            runNow();
        },
    };
}
