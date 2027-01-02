// The cards of the home page, which move along by themselves. They wait while they are pointed at or have the keyboard's
// focus, and never move by themselves for a reader who asks for less motion.

/** Where to scroll to, one step on (1) or back (-1) from a position, going round at either end. */
export function nextPosition(position, step, max, direction) {
    // A browser's positions can be a fraction of a pixel short of an end.
    if (direction > 0) return position >= max - 2 ? 0 : Math.min(position + step, max);
    return position <= 2 ? max : Math.max(position - step, 0);
}

export function mountCarousel(carousel, { interval = 6000 } = {}) {
    const track = carousel.querySelector('ul');
    const play = carousel.querySelector('.carousel-play');
    const reduced = matchMedia('(prefers-reduced-motion: reduce)');
    let playing = true;
    let pointed = false;
    let focused = false;
    let timer = null;

    const move = direction => {
        const step = track.children[1].offsetLeft - track.children[0].offsetLeft;
        const left = nextPosition(track.scrollLeft, step, track.scrollWidth - track.clientWidth, direction);
        track.scrollTo({ left, behavior: reduced.matches ? 'auto' : 'smooth' });
    };

    // Starts the wait again, or stops it.
    const update = () => {
        clearInterval(timer);
        timer = playing && !pointed && !focused && !reduced.matches && !document.hidden
            ? setInterval(() => move(1), interval)
            : null;
        play.hidden = reduced.matches;
        play.toggleAttribute('data-paused', !playing);
        play.setAttribute('aria-label', playing ? 'Pause the cards' : 'Play the cards');
    };

    const set = change => {
        change();
        update();
    };

    play.addEventListener('click', () => set(() => playing = !playing));
    for (const [name, direction] of [['prev', -1], ['next', 1]]) {
        carousel.querySelector(`.carousel-${name}`).addEventListener('click', () => set(() => move(direction)));
    }

    track.addEventListener('pointerenter', event => set(() => pointed = event.pointerType === 'mouse'));
    track.addEventListener('pointerleave', () => set(() => pointed = false));
    // A finger has no way to point without touching, so a touch stops the cards until they are played again.
    track.addEventListener('pointerdown', event => {
        if (event.pointerType !== 'mouse') set(() => playing = false);
    });

    // The pause button's own focus does not count, or pressing play would do nothing until the focus left it.
    const holds = element => element !== null && element !== play && carousel.contains(element);
    carousel.addEventListener('focusin', event => set(() => focused = holds(event.target)));
    carousel.addEventListener('focusout', event => set(() => focused = holds(event.relatedTarget)));

    document.addEventListener('visibilitychange', update);
    reduced.addEventListener('change', update);

    // So that the row can be scrolled with the arrow keys.
    track.tabIndex = 0;
    carousel.classList.add('ready');
    update();
}
