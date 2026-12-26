#!/usr/bin/env python3
"""CPU profile of a .NET process on macOS, from the system's sample tool and the runtime's perf map.

    python3 benchmarks/sample.py [--warm S] [--seconds S] [--stacks NAME] -- command args...

It is here because the EventPipe sampler (dotnet-trace) can only stop a thread where the runtime can suspend it, which
puts the time of one method on another. This one stops threads anywhere, and sees the runtime's own code too.
"""
import argparse, bisect, collections, os, re, subprocess, sys, tempfile, time

WAITING = re.compile(r"__psynch_cvwait|__psynch_mutexwait|kevent|semaphore_wait|semaphore_timedwait|mach_msg|"
                     r"__workq_kernreturn|__ulock_wait|__semwait|__select|__wait4|^read |^poll |__accept|__recv|"
                     r"__open_nocancel|__poll_nocancel|__read_nocancel|WaitForFinalizerEvent|start_wqthread")
LINE = re.compile(r"^([ +!:|]+)(\d+) (.*)$")


def perf_map(path):
    starts, entries = [], []
    for line in open(path, errors="replace"):
        parts = line.rstrip("\n").split(" ", 2)
        if len(parts) == 3:
            entries.append((int(parts[0], 16), int(parts[1], 16), parts[2]))
    entries.sort()
    return [e[0] for e in entries], entries


def name_of(text, starts, entries):
    address = re.search(r"\[0x([0-9a-f]+)", text)
    if text.startswith("???") and address:
        at = int(address.group(1), 16)
        i = bisect.bisect_right(starts, at) - 1
        if i >= 0 and at < entries[i][0] + entries[i][1]:
            return "jit " + entries[i][2]
        return "unknown"
    return re.sub(r"\s+\(in [^)]*\).*$", "", text)


def stacks(report, starts, entries):
    """Yields (frames with the leaf first, samples at the leaf) from the call graph of a sample report."""
    graph = report.split("Call graph:", 1)[1].split("Total number in stack", 1)[0]
    path = []  # [depth, name, count, count of children]

    def close(depth):
        while path and path[-1][0] >= depth:
            _, _, count, children = path[-1]
            if count > children:
                yield [f[1] for f in reversed(path)], count - children
            path.pop()

    for line in graph.splitlines():
        match = LINE.match(line)
        if not match:
            continue
        depth, count, text = len(match.group(1)), int(match.group(2)), match.group(3)
        yield from close(depth)
        if path:
            path[-1][3] += count
        path.append([depth, name_of(text, starts, entries), count, 0])
    yield from close(0)


def lispish_method(frames):
    for frame in frames:
        if frame.startswith("jit ") and re.search(r"\[Lispish(\.Web)?\]", frame):
            method = re.search(r"\[Lispish(?:\.Web)?\] ([^\[(]*(?:\[[^\]]*\])?[^(]*)\(", frame)
            return re.sub(r"Lispish\.", "", method.group(1).split()[-1]) if method else frame[4:100]
    return "(no Lispish method)"


def leaf_kind(frames):
    leaf = frames[0]
    if "_tlv_get_addr" in leaf:
        return "runtime: thread-static access"
    if any("gc_heap::" in f or "WKS::" in f or "SVR::" in f for f in frames):
        return "GC: collecting and allocating"
    if re.search(r"JIT_New|RhpNew|AllocateSz|AllocateObject|JIT_Box|Alloc", leaf):
        return "runtime: allocation"
    if re.search(r"WriteBarrier|BulkMoveWithWriteBarrier|memmove|memset|bzero", leaf):
        return "runtime: write barrier, copying, clearing"
    if re.search(r"CastHelpers|IsInstanceOf|ChkCast", leaf):
        return "runtime: type tests and casts"
    if any("::JIT" in f or "Compiler::" in f or "jitNativeCode" in f or "CILJit" in f for f in frames):
        return "runtime: JIT compiling"
    if re.search(r"Exception|Unwind|StackFrameIterator", " ".join(frames[:6])):
        return "runtime: exceptions and stack walking"
    if leaf.startswith("jit stub"):
        return "runtime: stubs and thunks"
    if leaf.startswith("jit "):
        return "managed code"
    return "runtime: other native"


def table(title, counts, total, rows):
    print(f"\n{title}")
    for key, count in counts.most_common(rows):
        print(f"  {count / total:6.1%}  {key}")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--warm", type=float, default=4)
    parser.add_argument("--seconds", type=int, default=5)
    parser.add_argument("--rows", type=int, default=14)
    stacked = parser.add_mutually_exclusive_group()
    stacked.add_argument("--stacks", help="also show the commonest stacks of samples whose self or nearest Lispish method has this in it")
    stacked.add_argument("--under-kind", help="also show the commonest callers of samples of this kind, such as JIT")
    parser.add_argument("command", nargs="+")
    args = parser.parse_args()

    with tempfile.TemporaryDirectory() as folder:
        env = dict(os.environ, DOTNET_PerfMapEnabled="1", DOTNET_PerfMapJitDumpPath=folder)
        process = subprocess.Popen(args.command, env=env, stdout=subprocess.DEVNULL)
        try:
            time.sleep(args.warm)
            out = os.path.join(folder, "sample.txt")
            subprocess.run(["sample", str(process.pid), str(args.seconds), "1", "-mayDie", "-file", out],
                           check=True, capture_output=True)
            starts, entries = perf_map(os.path.join(folder, f"perf-{process.pid}.map"))
            report = open(out, errors="replace").read()
        finally:
            process.kill()

    kinds, methods, leaves, under = (collections.Counter() for _ in range(4))
    for frames, count in stacks(report, starts, entries):
        if WAITING.search(frames[0]):
            continue
        method = lispish_method(frames)
        kinds[leaf_kind(frames)] += count
        methods[method] += count
        leaves[re.sub(r"instance |class |value ", "", frames[0])[:150]] += count
        if args.under_kind and args.under_kind in leaf_kind(frames):
            managed = [f for f in frames if f.startswith("jit ") and not f.startswith("jit stub")]
            under["\n            ".join(f[:170] for f in managed[:5])] += count
        if args.stacks and (args.stacks in method or args.stacks in frames[0]):
            under["\n            ".join(f[:140] for f in frames[:7])] += count

    total = sum(kinds.values())
    print(f"samples of running threads: {total}")
    table("What the CPU is doing", kinds, total, args.rows)
    table("By the nearest Lispish method (with what it calls outside Lispish)", methods, total, args.rows)
    table("Self time", leaves, total, args.rows)
    if args.stacks or args.under_kind:
        table(f"Stacks under {args.stacks or args.under_kind}", under, total, 6)


if __name__ == "__main__":
    main()
