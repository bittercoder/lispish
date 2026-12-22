# Channel stages

The `ch/` functions run the common shapes of a pipeline on [channels](channels.md): map, filter, batch, merge and so on.
Each starts its work now and gives its output channel, so a `->>` chain reads in the order the data flows. The channel
being read is always the last argument, and the options are keyword pairs before it.

```lisp
(await (ch/into #() (->> (to-chan (range 1 10))
                         (ch/filter odd?)
                         (ch/map (lambda (x) (* x x))))))
;=> #(1 9 25 49 81)
```

A stage owns its input. It closes its output when the input has closed and drained. If the output is closed, or a stage
fails, the input is closed too, so the producers upstream see their puts give `false` and stop.

## The stages

| Call | Gives |
|------|-------|
| `(ch/map f option... in)` | a channel of `(f item)`; a `nil` result gives no item |
| `(ch/filter pred option... in)` | a channel of the items for which `pred` is true |
| `(ch/mapcat f option... in)` | a channel of the items of each sequence `(f item)` |
| `(ch/batch n option... in)` | a channel of vectors of `n` items, and the rest at the end; `:timeout ms` emits a partial one |
| `(ch/distinct option... in)` | a channel of each item the first time it is seen; `:by key-fn` |
| `(ch/take n in)` | a channel of the first `n` items; then `in` is closed |
| `(ch/merge option... in...)` | one channel of the items of all the inputs; the options come first |
| `(ch/split classify :ports #(...) in)` | a map from each port to a channel; `(classify item)` names the port |
| `(ch/pipe to in)` | puts the items of `in` on `to`, closes it after, and gives `to` |
| `(ch/each f option... in)` | a task that completes when `in` has drained |
| `(ch/sink x option... in)` | a task; `x` is a channel to put on, or a function to call |
| `(ch/reduce f init in)` | a task for the result of reducing the items |
| `(ch/into coll in)` | a task for `coll` with the items added, in order |

A function given to a stage may be a plain function or one that gives a task, such as an `async-lambda`. The task is awaited.

## Options

| Option | Meaning |
|--------|---------|
| `:parallel n` | `n` workers (`map`, `filter`, `mapcat`, `each`, `sink`) |
| `:ordered false` | emit in completion order; the default keeps the order of the input |
| `:buffer n` | the buffer of the output channel; the default is 0, a rendezvous |
| `:overflow :slide` or `:drop` | what a full buffer does; needs `:buffer` of 1 or more |
| `:drop-if pred` | skip an item for which `(pred item)` is true, before the function |
| `:retry n`, `:backoff ms` | call the function again after a failure, waiting between the calls; `:backoff {:initial 10 :factor 2 :max 1000}` grows |
| `:on-error :skip` | drop an item whose function still fails, instead of failing the stage |

`:id` and `:label` are accepted and ignored: they name nodes of a flow. An option that is not known is an error.

## Parallel work and order

With `:parallel 4` four workers call the function at once. By default the results still come out in the order of the
input, so a slow item holds back the ones after it, and the buffers keep the workers busy meanwhile.

```lisp
(await (ch/into #() (ch/map (async-lambda (x)
                              (when (= x 1) (<! (timeout 30)))
                              x)
                            :parallel 3 (to-chan '(1 2 3)))))
;=> #(1 2 3)
```

With `:ordered false` an item is emitted as soon as it is done.

```lisp
(define gate (chan))
(define out (ch/map (async-lambda (x) (when (= x 1) (<! gate)) x)
                    :parallel 2 :ordered false (to-chan '(1 2))))

(define-async (first-two)
  (let (a (<! out))
    (close! gate)
    (list a (<! out))))

(await (first-two))
;=> (2 1)
```

## Batches

`ch/batch` groups items. At the end the rest is emitted as a smaller batch, and with `:timeout ms` a partial batch is
emitted that long after its first item arrived, so that a quiet source does not hold items back.

```lisp
(await (ch/into #() (ch/batch 3 (to-chan (range 1 8)))))
;=> #(#(1 2 3) #(4 5 6) #(7))
```

## Errors

If the function of a stage throws (after any `:retry`, and unless `:on-error :skip`), the stage closes its output with that
error and closes its input. The results before it are still given; then a take throws the error, and the next stage
fails the same way, so the error runs down the chain to a terminal `ch/each`, `ch/sink`, `ch/reduce` or `ch/into`, whose
task throws it. The producers upstream see closed channels and stop.

```lisp
(define source (chan 1))
(define producer
  (go (let (i (atom 0))
        (while (>! source (swap! i inc)) nil)
        :stopped)))

(define-async (run)
  (let (result (try (await (ch/each (lambda (x) x)
                                    (->> source
                                         (ch/map inc)
                                         (ch/map (lambda (x) (if (= x 5) (throw (new System.InvalidOperationException "no fives")) x)))
                                         (ch/map str))))
                 (catch System.Exception e (.Message e))))
    (list result (await producer))))

(await (run))
;=> ("no fives" :stopped)
```

## Merging and splitting

`ch/merge` is the one stage with its inputs after the options, because it has several. `ch/split` gives a map from port to
channel, and an item whose class is not a port fails the stage.

```lisp
(define ports (ch/split (lambda (x) (if (even? x) :even :odd))
                        :ports #(:even :odd) :buffer 8
                        (to-chan (range 1 7))))

(define-async (both)
  (list (await (ch/into #() (get ports :even)))
        (await (ch/into #() (get ports :odd)))))

(await (both))
;=> (#(2 4 6) #(1 3 5))
```

## The stage table

Each stage is also an entry of the stage table that describes [flows](flow-spec.md). `(get (flow/stage :map) :run)` is the
function that runs the op on channels: it is called with the node's positional arguments, then its options as keyword
pairs, then the input channel (or, for `:merge`, the input channels). `(apply run f :parallel 4 (list in))` is the same
as `(ch/map f :parallel 4 in)`.
