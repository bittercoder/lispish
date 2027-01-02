# Channel stages

The `ch/` functions build a pipeline out of [channels](channels.md): map, filter, batch, merge and more. Each one is a
*stage*, which starts working as soon as you call it.

```lisp
(await (ch/into [] (->> (to-chan (range 1 10))
                        (ch/filter odd?)
                        (ch/map (fn [(x :type Integer)] (* x x))))))
;=> [1 9 25 49 81]
```

The channel a stage reads is its last argument, so a `->>` chain reads in the order the data flows. Options are keyword
pairs before the channel.

A stage owns its input. It closes its output once the input is closed and empty. If the stage fails, or finds its output
closed when it puts, it closes the input, so producers see their puts return `false`. `ch/split` has several outputs,
so it closes the input only once [all of them are closed](#merging-and-splitting).

## The stages

These stages return channels. A function you give one can return a task, as a `fn-async` does. The stage awaits it.

| Call | Returns |
|------|---------|
| `(ch/map f option... in)` | a channel of `(f item)`. A `nil` result adds nothing |
| `(ch/filter pred option... in)` | a channel of the items for which `pred` is true |
| `(ch/mapcat f option... in)` | a channel of the items of each sequence `(f item)` |
| `(ch/batch n option... in)` | a channel of vectors of `n` items |
| `(ch/distinct option... in)` | a channel without repeats. `:by key-fn` compares keys |
| `(ch/take n option... in)` | a channel of the first `n` items. Then `in` is closed |
| `(ch/merge option... in...)` | one channel of the items of all the inputs |
| `(ch/split classify :ports [...] option... in)` | a map from each port to a channel |

`ch/distinct` remembers every key it has seen.

### Batches

`ch/batch` emits what's left as a smaller batch when the input closes. With `:timeout ms`, it also emits a partial batch
that long after the batch's first item arrived.

```lisp
(await (ch/into [] (ch/batch 3 (to-chan (range 1 8)))))
;=> [[1 2 3] [4 5 6] [7]]
```

### Merging and splitting

`ch/merge` has several inputs, so they all go after the options. `ch/split` calls `(classify item)` to get a port name
for each item. A name that isn't in `:ports` fails the stage.

Write the port names in `:ports`, and `lispish check` knows that `(get ports :even)` is a channel. If you pass the names
in a variable, check what `get` returns with `expect`, because the name you ask for may not be one of them.

```lisp
(def ports (ch/split (fn [(x :type Integer)] (if (even? x) :even :odd))
                     :ports [:even :odd] :buffer 8
                     (to-chan (range 1 7))))

(list (await (ch/into [] (get ports :even)))
      (await (ch/into [] (get ports :odd))))
;=> ([2 4 6] [1 3 5])
```

A port that nothing reads holds back the other ports once its buffer is full. If you close a port, the split drops its
items and carries on. [`chan-info`](channels.md#looking-inside) counts them in that port's `:dropped`.

```lisp
(def numbers (chan))
(def ports (ch/split (fn [(x :type Integer)] (if (even? x) :even :odd))
                     :ports [:even :odd] :buffer 8 numbers))
(def evens (get ports :even))
(close! evens)
(onto-chan! numbers (range 1 7))

(list (await (ch/into [] (get ports :odd)))
      (get (chan-info evens) :dropped))
;=> ([1 3 5] 3)
```

## Finishing a pipeline

These return a task or a channel you already have.

| Call | What it does |
|------|--------------|
| `(ch/each f option... in)` | calls `(f item)` for each item. The task completes once `in` is closed and empty |
| `(ch/sink x option... in)` | the same, or puts each item on `x` if it's a channel |
| `(ch/reduce f init in)` | returns a task for the result of reducing the items |
| `(ch/into coll in)` | returns a task for `coll` with the items added, in order |
| `(ch/pipe to in)` | puts the items of `in` on `to` and returns `to` |

`ch/pipe` closes `to` when `in` closes, unless you pass `:close-sink false`. `ch/sink` leaves its channel open, unless
you pass `:close-sink true`.

## Options

| Option | Meaning | Stages |
|--------|---------|--------|
| `:parallel n` | `n` workers call the function | map, filter, mapcat, each, sink |
| `:ordered false` | emit results as they finish | map, filter, mapcat |
| `:buffer n` | buffer of the output channel, 0 by default | those that return channels |
| `:overflow :slide` or `:drop` | what a full buffer does. Needs `:buffer` of 1 or more | those that return channels |
| `:drop-if pred` | skip an item if `(pred item)` is true | map, filter, mapcat, each, split |
| `:retry n` | call a failed function up to `n` more times | map, filter, mapcat, each, sink, split |
| `:backoff ms` | wait between those calls | map, filter, mapcat, each, sink, split |
| `:on-error :skip` | drop an item whose function still fails | map, filter, mapcat, each, sink, split |

`:backoff` can also be a map for a growing wait, such as `{:initial 10 :factor 2 :max 1000}`. An unknown option is an
error.

`:id` and `:label` name a node in a [flow](flows.md). Stages other than `ch/take` accept and ignore them.

### Parallel work and order

With `:parallel 4`, four workers call the function at once. The results still come out in input order, so a slow item
holds back the ones after it.

```lisp
(await (ch/into [] (ch/map (fn-async [x]
                             (when (= x 1) (<! (timeout 30)))
                             x)
                           :parallel 3 (to-chan '(1 2 3)))))
;=> [1 2 3]
```

With `:ordered false`, each result is emitted as soon as it's ready.

```lisp
(def gate (chan))
(def out (ch/map (fn-async [x] (when (= x 1) (<! gate)) x)
                 :parallel 2 :ordered false (to-chan '(1 2))))

(def a (<! out))
(close! gate)

(list a (<! out))
;=> (2 1)
```

## Errors

A stage fails when its function throws, after any retries and unless you gave `:on-error :skip`. It closes its input,
and closes its output with the error.

You can still take the earlier results. The next take throws the error. The next stage then fails the same way, so the
error reaches the `ch/each`, `ch/sink`, `ch/reduce` or `ch/into` at the end, whose task throws it. A `ch/each` or `ch/sink` task that
[nothing looks at](async.md#errors-nothing-looks-at) is reported.

```lisp
(def source (chan 1))
(def producer
  (go (let [i (atom 0)]
        (while (>! source (swap! i inc)) nil)
        :stopped)))

(def result
  (try (await (ch/each (fn [x] x)
                       (->> source
                            (ch/map inc)
                            (ch/map (fn [x] (if (= x 5) (throw (new System.InvalidOperationException "no fives")) x)))
                            (ch/map str))))
       (catch System.Exception e (.Message e))))

(list result (await producer))
;=> ("no fives" :stopped)
```
