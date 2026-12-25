// What the pages do: hide and show the navigation, search, give headings a link to themselves, and follow the reader
// down the page in "On this page".
import { buildIndex, search } from './search.js';

const $ = (selector, from = document) => from.querySelector(selector);
const $$ = (selector, from = document) => [...from.querySelectorAll(selector)];
const el = (name, attributes = {}, ...children) => {
    const element = document.createElement(name);
    for (const [key, value] of Object.entries(attributes)) element.setAttribute(key, value);
    element.append(...children);
    return element;
};

export function mountDocs({ root, index: indexUrl }) {
    mountNavigation();
    mountSearch(root, indexUrl);
    mountHeadingLinks();
    mountContents();
    mountRowLinks();
}

// The navigation is at the side of the page, or a drawer on a narrow screen. Where there is room, whether it is shown
// is remembered.
function mountNavigation() {
    const html = document.documentElement;
    const toggle = $('#navtoggle');
    const narrow = matchMedia('(max-width: 52em)');
    const set = open => {
        html.dataset.nav = open ? 'open' : 'closed';
        toggle.setAttribute('aria-expanded', open);
        try {
            if (!narrow.matches) localStorage.setItem('lispish-nav', open ? 'open' : 'closed');
        } catch {
            // Where nothing can be stored, the choice lasts as long as the page.
        }
    };

    toggle.setAttribute('aria-expanded', html.dataset.nav !== 'closed');
    toggle.addEventListener('click', () => set(html.dataset.nav !== 'open'));
    $('#scrim').addEventListener('click', () => set(false));
    // A link in the drawer is followed to a page of its own, but a link within the page leaves the drawer in the way.
    $('#side').addEventListener('click', event => {
        if (narrow.matches && event.target.closest('a')) set(false);
    });
    document.addEventListener('keydown', event => {
        if (event.key === 'Escape' && narrow.matches && html.dataset.nav === 'open' && !$('#search').matches(':focus')) set(false);
    });
}

function mountSearch(root, indexUrl) {
    const box = $('#search');
    const list = $('#results');

    let index = null;
    let loading = null;
    let failed = false;
    let shown = [];
    let selected = -1;

    const load = () => loading ??= fetch(indexUrl)
        .then(response => response.ok ? response.json() : Promise.reject(new Error(response.statusText)))
        .then(data => { index = buildIndex(data); })
        .catch(() => { failed = true; })
        .then(render);

    const open = isOpen => {
        list.hidden = !isOpen;
        box.setAttribute('aria-expanded', isOpen);
        if (!isOpen) box.removeAttribute('aria-activedescendant');
    };

    // Pieces of a text, with the ranges that were found in it marked.
    const marked = (text, ranges) => {
        const nodes = [];
        let at = 0;
        for (const [from, to] of ranges) {
            if (from > at) nodes.push(text.slice(at, from));
            nodes.push(el('mark', {}, text.slice(from, to)));
            at = to;
        }

        if (at < text.length) nodes.push(text.slice(at));
        return nodes;
    };

    function render() {
        const query = box.value.trim();
        if (query.length === 0) return open(false);
        open(true);
        selected = -1;

        if (failed) return list.replaceChildren(el('p', { class: 'r-none' }, 'Search needs the pages to be served, not opened as files.'));
        if (!index) return list.replaceChildren(el('p', { class: 'r-none' }, 'Loading…'));

        shown = search(index, query);
        if (shown.length === 0) return list.replaceChildren(el('p', { class: 'r-none' }, `Nothing found for “${query}”`));

        list.replaceChildren(...shown.map((result, i) => {
            // The page's own entry has its title for a heading already.
            const { area, chapter, title } = result.page;
            const where = [area, chapter === area ? '' : chapter, result.entry.heading === title ? '' : title]
                .filter(Boolean).join(' › ') || 'Page';
            const snippet = result.snippet;
            return el('a', { href: root + result.url, role: 'option', id: `result-${i}`, 'aria-selected': 'false' },
                el('span', { class: 'r-title' }, ...marked(result.entry.heading, result.headingRanges)),
                el('span', { class: 'r-page' }, where),
                snippet.text.length > 0
                    ? el('span', { class: `r-snippet${snippet.kind === 'code' ? ' r-code' : ''}` }, ...marked(snippet.text, snippet.ranges))
                    : '');
        }));
        select(0);
    }

    function select(i) {
        const items = $$('a', list);
        if (items.length === 0) return;
        selected = (i + items.length) % items.length;
        items.forEach((item, at) => item.setAttribute('aria-selected', at === selected));
        box.setAttribute('aria-activedescendant', items[selected].id);
        items[selected].scrollIntoView({ block: 'nearest' });
    }

    box.addEventListener('focus', () => { load(); if (box.value.trim()) render(); });
    box.addEventListener('input', () => { load(); render(); });
    box.addEventListener('keydown', event => {
        if (event.key === 'ArrowDown') { select(selected + 1); event.preventDefault(); }
        else if (event.key === 'ArrowUp') { select(selected - 1); event.preventDefault(); }
        else if (event.key === 'Enter' && shown[selected]) { location.href = root + shown[selected].url; }
        else if (event.key === 'Escape') {
            if (box.value === '') box.blur();
            box.value = '';
            open(false);
        }
    });
    list.addEventListener('mousemove', event => {
        const item = event.target.closest('a');
        if (item) select($$('a', list).indexOf(item));
    });
    // A result that is on the page being read is followed without loading it again, so the search closes.
    list.addEventListener('click', () => setTimeout(() => open(false)));
    document.addEventListener('click', event => {
        if (!event.target.closest('.searchbox')) open(false);
    });
    document.addEventListener('keydown', event => {
        const typing = /^(input|textarea|select)$/i.test(document.activeElement?.tagName) || document.activeElement?.isContentEditable;
        if ((event.key === 'k' && (event.metaKey || event.ctrlKey)) || (event.key === '/' && !typing)) {
            event.preventDefault();
            box.focus();
            box.select();
        }
    });
}

// A link icon shows beside a heading that is hovered. Clicking the heading puts it in the address, scrolls it into view
// and copies the link.
function mountHeadingLinks() {
    const toast = el('div', { class: 'toast', role: 'status' });
    document.body.append(toast);
    let timer;
    const say = text => {
        toast.textContent = text;
        toast.classList.add('on');
        clearTimeout(timer);
        timer = setTimeout(() => toast.classList.remove('on'), 1600);
    };

    for (const heading of $$('.article :is(h1, h2, h3)[id]').filter(heading => !heading.closest('.cards'))) {
        const anchor = el('a', { class: 'anchor', href: `#${heading.id}`, 'aria-label': `Link to “${heading.textContent}”` });
        anchor.innerHTML = '<svg viewBox="0 0 24 24" aria-hidden="true"><path d="M10 14a4 4 0 0 0 5.7 0l3-3a4 4 0 0 0-5.7-5.7l-1 1"/><path d="M14 10a4 4 0 0 0-5.7 0l-3 3a4 4 0 0 0 5.7 5.7l1-1"/></svg>';
        heading.append(anchor);
        heading.classList.add('linked');
        heading.addEventListener('click', event => {
            if (event.target.closest('a:not(.anchor)')) return;
            event.preventDefault();
            history.replaceState(null, '', `#${heading.id}`);
            heading.scrollIntoView({ behavior: matchMedia('(prefers-reduced-motion: reduce)').matches ? 'auto' : 'smooth', block: 'start' });
            say('Link copied');
            navigator.clipboard?.writeText(location.href).catch(() => say('Link set in the address bar'));
        });
    }
}

// The section being read is the one that "On this page" shows as current.
// A row of a table of names, as the reference's, is a link as a whole: a click anywhere in it follows the link in it, except
// where a link was clicked, which does that itself, or text is being selected.
function mountRowLinks() {
    document.addEventListener('click', event => {
        if (event.defaultPrevented || event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
        const row = event.target.closest('.reference-names tbody tr');
        const link = row && $('a', row);
        if (!link || event.target.closest('a') || String(getSelection()).length > 0) return;
        link.click();
    });
}

function mountContents() {
    const links = $$('.toc a');
    if (links.length === 0) return;
    const sections = new Map(links.map(link => [document.getElementById(link.getAttribute('href').slice(1)), link]));
    const observer = new IntersectionObserver(entries => {
        for (const entry of entries) {
            if (!entry.isIntersecting) continue;
            for (const link of links) link.removeAttribute('aria-current');
            sections.get(entry.target)?.setAttribute('aria-current', 'location');
        }
    }, { rootMargin: '0px 0px -75% 0px' });
    for (const section of sections.keys()) if (section) observer.observe(section);
}
