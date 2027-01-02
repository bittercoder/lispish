# Frames from rows as they arrive

Data often arrives a row at a time, from a [channel](channels.md), a [process](processes.md) or a
[flow](flows-overview.md). `f/from-chan` collects what a channel returns into one [frame](data-frames.md), once the
channel closes. It returns a task.

```lisp
(require lispish.frames :as f)
(def orders (chan))
(onto-chan! orders (list {:fruit "apple" :units 3} {:fruit "pear" :units 1}))

(await (f/from-chan orders))
```

The channel can return rows, such as maps or records, or whole frames. `to-chan` puts the rows of a frame on a channel,
as it does for any sequence.

If something goes wrong while you produce rows, [close the channel with the error](channels.md#closing). The task then
throws it, so a short table can't pass for a complete one.

```lisp
(require lispish.frames :as f)
(def orders (chan 1))
(offer! orders {:fruit "apple" :units 3})
(close! orders "the connection dropped")

(await (f/from-chan orders))
;error> await: the connection dropped
```

## Batches

`(f/batch n source)` returns a channel of frames with `n` rows each. The last one holds what's left. The source is a
frame, a channel of rows or a [plan that reads a large file](frames-streaming.md#batches-in-your-own-code).

```lisp
(require lispish.frames :as f)
(def orders (f/columns :fruit ["apple" "pear" "fig"] :units [3 1 5]))

(map f/shape (expect (Vector Frame) (await (ch/into [] (f/batch 2 orders)))))
;=> ([2 2] [1 2])
```

A channel doesn't say what it holds, so [`expect`](strict-mode.md) states that these are frames.

`f/batch` is a [channel stage](channel-stages.md), so its source goes last. It reads only a little ahead of what you
take. An error from the source comes out of its channel too.

A slow source can leave a batch waiting to fill. `:timeout ms` returns a smaller frame that long after its first row
arrived. `:buffer k` keeps up to `k` frames ready.

```lisp
(require lispish.frames :as f)
(def orders (chan))
(def batches (f/batch 100 :timeout 20 orders))

(>! orders {:fruit "apple" :units 3})   ; one row, and no more for now
(<! batches)
```

Batches of a frame keep its columns and their types. A batch made from rows finds its own
[column types](frames-creating.md#column-types). Columns made from maps are in order of name.

## A table that keeps up

Give a frame an id with [`update-display`](displayable-protocol.md#showing-a-value-while-a-program-runs), and each one
you show replaces the last. This keeps a total for each fruit while the orders come in. It keeps only the totals and the
latest batch, however many orders there are.

```lisp
(require lispish.frames :as f)
(def orders (to-chan (list {:fruit "apple" :units 3} {:fruit "pear" :units 1}
                           {:fruit "apple" :units 2} {:fruit "fig" :units 5})))
(defn totals [(frame :type Frame)] (f/agg (f/group-by frame :fruit) :units (sum :units)))

(def seen (atom (f/columns)))
(doseq-chan [batch (f/batch 2 orders)]
  (display! (update-display "totals" (swap! seen (fn [so-far] (totals (f/append so-far (expect Frame batch))))))))
```

A script prints each table in turn. To show only the latest rows of a growing frame, show `(f/tail frame 10)`.

## Work in other processes

A frame never changes, so you can [send it to a process](process-sharing.md) or give it to `spawn` without copying its
columns. [Processes](processes.md) run on several threads, so they can summarise parts of a frame at the same time.

```lisp
(require lispish.frames :as f)
(def orders (f/columns :fruit ["apple" "pear" "apple" "fig"] :units [3 1 2 5]))
(defn totals [(frame :type Frame)] (f/agg (f/group-by frame :fruit) :units (sum :units)))

; A channel that gets the totals of one part, or the error that stopped them
(defn totals-elsewhere [(part :type Frame)]
  (let [answer (chan 1)]
    (spawn (fn []
             (try (offer! answer (totals part))
                  (close! answer)
               (catch System.Exception e (close! answer e)))))
    answer))

(def parts (expect (Vector Frame) (await (ch/into [] (f/batch 2 orders)))))
(def answers (map totals-elsewhere parts))
(def partial (await (f/from-chan (apply ch/merge answers))))

(f/sort-by (totals partial) :fruit)
```

The answers arrive in any order, so the last line sorts them. It totals them again because a fruit can be in several
parts.

## Frames in a flow

A frame is a value like any other, so a flow's nodes can take and return frames. To end with one frame, send the sink to
a channel and collect it.

```lisp
(require lispish.frames :as f)
(def orders (f/columns :fruit ["apple" "pear" "fig"] :units [3 1 5]))

(def out (chan))
(def priced (f/from-chan out))

(flow pricing
  (parts (flow/source (f/batch 2 orders)))
  (price (flow/map (fn [part] (f/with part :cost (* :units 0.50M)))) :in parts)
  (done  (flow/sink out :close-sink true) :in price))

(await (flow/run pricing))
(await priced)
```

Await `flow/run` before the frame. A [flow that fails](flows-running.md#when-a-node-fails) throws there, and it doesn't
close its sink channel.

A source that returns rows, such as a `flow/source` of a list of maps, can feed a `flow/batch` node. Follow it with
`(flow/map f/from)` to make each batch a frame.
