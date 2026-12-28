// The parts of the Playground's debugger that need neither a page nor the runtime: moving about a recorded run and
// saying what a step of it did. A run is what Exports.RecordAsync gives.

const depth = step => step.stack.length;

export function stepOver(steps, at) {
    const level = depth(steps[at]);
    let next = at + 1;
    while (next < steps.length - 1 && depth(steps[next]) > level) next++;
    return Math.min(next, steps.length - 1);
}

const isBreakpoint = (step, lines, nodes) =>
    step.kind === 'line' && lines.has(step.line) || step.kind === 'node' && nodes.has(step.node);

export function nextBreakpoint(steps, at, lines, nodes) {
    const found = steps.findIndex((step, i) => i > at && isBreakpoint(step, lines, nodes));
    return found < 0 ? steps.length - 1 : found;
}

export const firstStop = (steps, lines, nodes) =>
    Math.max(0, steps.findIndex(step => isBreakpoint(step, lines, nodes)));

const startsCall = (steps, at) => steps[at].kind === 'line' && at > 0 && depth(steps[at]) > depth(steps[at - 1]);

export function story(steps, at, output) {
    const step = steps[at];
    switch (step.kind) {
        case 'node':
            return `${step.item} enters ${step.node}.`;
        case 'return':
            return `${step.returned.name} gave back ${step.returned.value}.`;
        case 'end':
            return output.some(shown => shown.kind === 'error')
                ? 'The program stopped with an error.'
                : 'Finished. Drag the slider to go back to any moment.';
        default:
            return startsCall(steps, at) ? `${step.stack[0].call} starts.` : `Line ${step.line} is next.`;
    }
}

export function hint(steps, at) {
    const step = steps[at];
    if (step.kind === 'node') return `item = ${step.item}`;
    if (step.kind === 'return') return `→ ${step.returned.value}`;
    return startsCall(steps, at) ? step.stack[0].call : '';
}

export function changedNames(before, now) {
    const old = new Map(before.map(variable => [variable.name, variable.value]));
    return new Set(now.filter(variable => old.get(variable.name) !== variable.value).map(variable => variable.name));
}

export function nodeCounts(steps, at) {
    const counts = new Map();
    for (const step of steps.slice(0, at + 1))
        if (step.kind === 'node') counts.set(step.node, (counts.get(step.node) ?? 0) + 1);
    return counts;
}
