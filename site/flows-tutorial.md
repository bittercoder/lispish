# Tutorial: an order pipeline

This page builds one program from start to finish: a pipeline that takes orders, turns away the bad ones, prices
the rest, books them and sends them off to the warehouse of their region. It is built three times, each time with
more of the work done for you, and then it is run, drawn, watched, tested, debugged and measured. Every example runs
by itself, and the checks on this page run them, so what is shown is what happens.

The pages that this one draws on are [channels](channels.md), [channel stages](channel-stages.md),
[mult and pub](channel-broadcast.md), [flows](flows.md), [drawing a flow](flow-render.md), the
[specification](flow-spec.md), [flow metrics](flow-metrics.md) and [debugging](debugging.md). The
[overview](flows-overview.md) says where each fits.

An order is a map, `{:id 2 :qty 3 :region :us}`. Orders with a quantity of zero or less are rejected. The others get a
`:price`, and are packed in the warehouse of their `:region`, which is `:eu` or `:us`.

## 1. By hand, with channels and select

A [channel](channels.md) is a queue that tasks wait on. One task checks the orders and puts each on `valid` or
`rejected`; another waits on both with `select`, and takes whichever has something. A closed channel gives `nil`, so
when one does the task stops waiting on it by putting a channel that never gives anything in its place:

```lisp
(define orders (to-chan (list {:id 1 :qty 2 :region :eu}
                              {:id 2 :qty 3 :region :us}
                              {:id 3 :qty 0 :region :eu})))
(define valid (chan 4))
(define rejected (chan 4))
(define (push! a x) (swap! a (lambda (l) (cons x l))))

(define checker
  (go (doseq-chan (o orders)
        (if (> (get o :qty) 0) (>! valid o) (>! rejected o)))
      (close! valid)
      (close! rejected)))

(define-async (collect)
  (let (ok (atom (list)) bad (atom (list)) v valid r rejected)
    (while (or v r)
      (select ((<! (or v (chan))) o (if o (push! ok (get o :id)) (set! v nil)))
              ((<! (or r (chan))) o (if o (push! bad (get o :id)) (set! r nil)))))
    (list (reverse (deref ok)) (reverse (deref bad)))))

(await (collect))
;=> ((1 2) (3))
```

It works, and it is a lot of plumbing for one decision: every channel is made, closed and watched for by hand, and a
failure in `checker` would leave `collect` waiting for ever.

## 2. With stages

The `ch/` functions ([channel stages](channel-stages.md)) are the common shapes of that plumbing. Each starts its work
and gives its output channel, so a `->>` chain reads in the order that the data flows. `ch/split` is the check, `ch/map`
prices the orders on four workers, and a stage that fails closes its input and its output with the error, so nothing
waits for ever. The split has a buffer of 4 so that it can put an order aside while the other is not being read:

```lisp
(define (valid? order) (if (> (get order :qty) 0) :ok :rejected))
(define (price order) (assoc order :price (* 10 (get order :qty))))

(define ports (->> (to-chan (list {:id 1 :qty 2 :region :eu}
                                  {:id 2 :qty 3 :region :us}
                                  {:id 3 :qty 0 :region :eu}))
                   (ch/split valid? :ports #(:ok :rejected) :buffer 4)))

(define priced (->> (get ports :ok)
                    (ch/map price :parallel 4)))

(define-async (both)
  (list (map (lambda (o) (get o :price)) (await (ch/into #() priced)))
        (map (lambda (o) (get o :id)) (await (ch/into #() (get ports :rejected))))))

(await (both))
;=> ((20 30) (3))
```

Each stage is a running task with channels that nobody sees, so what a program like this is doing can only be found
out by reading it. It cannot be drawn, tested with other ends, or asked why it is stuck.

## 3. As a flow

A `flow` writes the same pipeline down as data ([flows](flows.md)). Each clause is a node,
`(id descriptor :in input...)`, and the descriptors are the `ch/` names with `flow/` in front. Nothing is started, so the
flow can be checked, drawn and changed before it runs. This is the whole of the pipeline, with the parts that the
others did not have:

- `check` is a `split` with two ports; `#(check :ok)` is the input that reads one of them;
- `announce` is a `mult`, which gives every order to the ledger, `book`, and to `by-region`;
- `by-region` is a `pub`, which gives each order to the one that subscribes to its region;
- `shipping` is a `merge` of the two packers;
- `(defaults :buffer 4)` sets the size of every edge's buffer, which is how far a producer can run ahead.

```lisp
(define (valid? order) (if (> (get order :qty) 0) :ok :rejected))
(define (price order) (assoc order :price (* 10 (get order :qty))))
(define (region order) (get order :region))
(define (pack order) (assoc order :packed true))

(define rejects (chan 10))
(define shipped (chan 10))
(define ledger (chan 10))

(flow fulfilment
  (defaults :buffer 4)
  (orders      (flow/source (list {:id 1 :qty 2 :region :eu}
                                  {:id 2 :qty 3 :region :us}
                                  {:id 3 :qty 0 :region :eu})))
  (check       (flow/split valid? :ports #(:ok :rejected)) :in orders)
  (price       (flow/map price :parallel 4) :in #(check :ok))
  (announce    (flow/mult) :in price)
  (book        (flow/sink ledger :close-sink true) :in announce)
  (by-region   (flow/pub region) :in announce)
  (pack-eu     (flow/map pack) :in #(by-region :eu))
  (pack-us     (flow/map pack) :in #(by-region :us))
  (shipping    (flow/merge) :in pack-eu pack-us)
  (out         (flow/sink shipped :close-sink true) :in shipping)
  (turned-away (flow/sink rejects :close-sink true) :in #(check :rejected)))

(get fulfilment :order)
;=> #(orders check price announce book by-region pack-eu pack-us shipping out turned-away)
```

## 4. Errors and retries

The price service is not always there. A node that raises an error is handled by its policy
([flows: when a node fails](flows.md#when-a-node-fails)). `:retry 2 :backoff 1` calls the function again, twice at most,
a millisecond after each failure, and what remains after that is the node's `:on-error`: `:fail-flow` by default, which
ends the flow, or `:skip` and `:dead-letter`. Here the price of order 2 fails on its first call:

```lisp
(define calls (atom 0))
(define (price order)
  (when (and (= (get order :id) 2) (< (swap! calls inc) 2))
    (raise-error "price service busy"))
  (assoc order :price (* 10 (get order :qty))))

(define (run-with policy)
  (flow/start
   (flow priced
     (orders (flow/source (list {:id 1 :qty 2} {:id 2 :qty 3})))
     (price  (flow/map price) :in orders)
     (out    (flow/sink (lambda (o) o)) :in price)
     (on-error price :retry (get policy :retry) :backoff 1 :then :fail-flow))))

(define without (run-with {:retry 0}))
(await (flow/wait without))
;=> :failed
(.Message (.Cause (flow/error without)))
;=> "price service busy (line 4, column 5)"
(.Item (flow/error without))
;=> {:id 2 :qty 3}
```

Retrying it makes the flow complete, and the retry is counted as an error of the node:

```lisp
(define calls (atom 0))
(define (price order)
  (when (and (= (get order :id) 2) (< (swap! calls inc) 2))
    (raise-error "price service busy"))
  (assoc order :price (* 10 (get order :qty))))

(define with-retry
  (flow/start
   (flow priced
     (orders (flow/source (list {:id 1 :qty 2} {:id 2 :qty 3})))
     (price  (flow/map price) :in orders)
     (out    (flow/sink (lambda (o) o)) :in price)
     (on-error price :retry 2 :backoff 1 :then :fail-flow))))

(await (flow/wait with-retry))
;=> :completed
(get (get (flow/%node-stats with-retry) 'price) :errors)
;=> 1
```

## 5. Running it

`flow/run` starts a flow, waits for it, and gives the result. The sinks of `fulfilment` are channels that were given to
it, and `:close-sink true` closes each when its part of the flow ends, so each can be read to the end. The packers run
at the same time, so the order that the two regions come out in is not fixed, and the example sorts by id:

```lisp
(define calls (atom 0))
(define (valid? order) (if (> (get order :qty) 0) :ok :rejected))
(define (price order)
  (when (and (= (get order :id) 2) (< (swap! calls inc) 2))
    (raise-error "price service busy"))
  (assoc order :price (* 10 (get order :qty))))
(define (region order) (get order :region))
(define (pack order) (assoc order :packed true))

(define rejects (chan 10))
(define shipped (chan 10))
(define ledger (chan 10))

(define graph
  (flow fulfilment
    (defaults :buffer 4)
    (orders      (flow/source (list {:id 1 :qty 2 :region :eu}
                                    {:id 2 :qty 3 :region :us}
                                    {:id 3 :qty 0 :region :eu})))
    (check       (flow/split valid? :ports #(:ok :rejected)) :in orders)
    (price       (flow/map price :parallel 4) :in #(check :ok))
    (announce    (flow/mult) :in price)
    (book        (flow/sink ledger :close-sink true) :in announce)
    (by-region   (flow/pub region) :in announce)
    (pack-eu     (flow/map pack) :in #(by-region :eu))
    (pack-us     (flow/map pack) :in #(by-region :us))
    (shipping    (flow/merge) :in pack-eu pack-us)
    (out         (flow/sink shipped :close-sink true) :in shipping)
    (turned-away (flow/sink rejects :close-sink true) :in #(check :rejected))
    (on-error price :retry 2 :backoff 1 :then :fail-flow)))

(define-async (ids chan-of-orders)
  (sort (map (lambda (o) (get o :id)) (await (ch/into #() chan-of-orders)))))

(define-async (everything)
  (await (flow/run graph))
  (list (await (ids shipped)) (await (ids ledger)) (await (ids rejects))))

(await (everything))
;=> ((1 2) (1 2) (3))
```

`flow/pause`, `flow/resume`, `flow/drain` and `flow/stop` steer a running flow, as [flows](flows.md#pause-drain-and-stop)
shows.

## 6. Drawing it

Because the flow is data, drawing it needs nothing to be running. A graph is displayable, so evaluating `graph`
draws it where the output can, and `flow/->mermaid` and `flow/->ascii` give the text of the diagram
([drawing a flow](flow-render.md)). `show-mermaid` draws the Mermaid text on this page:

```lisp
(define (valid? order) (if (> (get order :qty) 0) :ok :rejected))
(define (region order) (get order :region))
(define (price order) order)
(define (pack order) order)

(define graph
  (flow fulfilment
    (defaults :buffer 4)
    (orders      (flow/source (list)))
    (check       (flow/split valid? :ports #(:ok :rejected)) :in orders)
    (price       (flow/map price :parallel 4) :in #(check :ok))
    (announce    (flow/mult) :in price)
    (book        (flow/sink (lambda (o) o)) :in announce)
    (by-region   (flow/pub region) :in announce)
    (pack-eu     (flow/map pack) :in #(by-region :eu))
    (pack-us     (flow/map pack) :in #(by-region :us))
    (shipping    (flow/merge) :in pack-eu pack-us)
    (out         (flow/sink (lambda (o) o)) :in shipping)
    (turned-away (flow/sink (lambda (o) o)) :in #(check :rejected))))

(show-mermaid (flow/->mermaid graph))
```

The shapes say what a node is: a stadium for the source, diamonds for the split and the pub, a hexagon for the mult, a
circle for the merge and double-sided boxes for the sinks. The same graph as text, which is what a terminal shows:

```lisp
(define (valid? order) (if (> (get order :qty) 0) :ok :rejected))
(define (region order) (get order :region))
(define (price order) order)
(define (pack order) order)

(define graph
  (flow fulfilment
    (defaults :buffer 4)
    (orders      (flow/source (list)))
    (check       (flow/split valid? :ports #(:ok :rejected)) :in orders)
    (price       (flow/map price :parallel 4) :in #(check :ok))
    (announce    (flow/mult) :in price)
    (book        (flow/sink (lambda (o) o)) :in announce)
    (by-region   (flow/pub region) :in announce)
    (pack-eu     (flow/map pack) :in #(by-region :eu))
    (pack-us     (flow/map pack) :in #(by-region :us))
    (shipping    (flow/merge) :in pack-eu pack-us)
    (out         (flow/sink (lambda (o) o)) :in shipping)
    (turned-away (flow/sink (lambda (o) o)) :in #(check :rejected))))

(println (flow/->ascii graph))
;out> orders (source)
;out>   --> check
;out> check (split :ok :rejected)
;out>   [:ok] --> price
;out>   [:rejected] --> turned-away
;out> price (map x4)
;out>   --> announce
;out> announce (mult)
;out>   --> book
;out>   --> by-region
;out> book (sink)
;out> by-region (pub)
;out>   [:eu] --> pack-eu
;out>   [:us] --> pack-us
;out> pack-eu (map)
;out>   --> shipping
;out> pack-us (map)
;out>   --> shipping
;out> shipping (merge)
;out>   --> out
;out> out (sink)
;out> turned-away (sink)
```

In VS Code the same diagram is drawn beside the editor from the text of the `flow` form, without running it, and
redrawn as you type ([editor setup](editor-setup.md)).

## 7. Watching it

A running flow has a state, and `flow/inspect` takes a snapshot of it that the renderers draw: each node coloured by
what it is doing and each edge labelled with how full it is. To have something to look at, this run is held at the
pricing step by a gate. The gate is a channel that nothing is put on until the example says so, which makes what it
shows the same every time. `watch` shows the snapshot, and shows it again every `:every` milliseconds in the same
place, so on this page the diagram changes as the flow goes on:

```lisp
(define (valid? order) (if (> (get order :qty) 0) :ok :rejected))
(define (region order) (get order :region))
(define (pack order) (assoc order :packed true))
(define gate (promise-chan))
(define inbox (chan 10))
(define-async (wait-for pred)
  (let (tries (atom 0))
    (while (and (not (pred)) (< (swap! tries inc) 2000)) (<! (timeout 5)))))
(define-async (price order) (<! gate) (assoc order :price (* 10 (get order :qty))))

(define running
  (flow/start
   (flow fulfilment
     (defaults :buffer 4)
     (orders      (flow/source inbox))
     (check       (flow/split valid? :ports #(:ok :rejected)) :in orders)
     (price       (flow/map price) :in #(check :ok))
     (announce    (flow/mult) :in price)
     (book        (flow/sink (lambda (o) o)) :in announce)
     (by-region   (flow/pub region) :in announce)
     (pack-eu     (flow/map pack) :in #(by-region :eu))
     (pack-us     (flow/map pack) :in #(by-region :us))
     (shipping    (flow/merge) :in pack-eu pack-us)
     (out         (flow/sink (lambda (o) o)) :in shipping)
     (turned-away (flow/sink (lambda (o) o)) :in #(check :rejected)))))

(define handle (watch running :every 100))
(await (onto-chan! inbox (list {:id 1 :qty 2 :region :eu} {:id 2 :qty 3 :region :us}) :keep-open))
(await (wait-for (lambda () (= :running (get (get (get (flow/inspect running) :nodes) 'price) :state)))))
(get (get (get (flow/inspect running) :nodes) 'price) :state)
;=> :running
(close! gate)
(close! inbox)
(await (flow/wait running))
;=> :completed
(stop-watch handle)
```

In an editor, the debugger shows the same flow in a panel while the program runs, and a web host serves it
([editor setup](editor-setup.md#watching-flows-live), [serving flows](web.md)). A flow that fails to be watched live can
still be dumped at any time with `(println (flow/->ascii (flow/inspect running)))`.

### Why is it stuck?

`flow/why-stuck` reads one snapshot and says what holds a flow up. With a buffer of one in front of a stage that is
waiting on the gate, the source cannot put another order, and the stage is the bottleneck:

```lisp
(define gate (promise-chan))
(define inbox (chan 10))
(define-async (wait-for pred)
  (let (tries (atom 0))
    (while (and (not (pred)) (< (swap! tries inc) 2000)) (<! (timeout 5)))))
(define-async (price order) (<! gate) order)

(define running
  (flow/start
   (flow stuck
     (defaults :buffer 1)
     (orders (flow/source inbox))
     (price  (flow/map price) :in orders)
     (out    (flow/sink (lambda (o) o)) :in price))))

(await (onto-chan! inbox (range 6) :keep-open))
(await (wait-for (lambda () (= :blocked-on-put (get (get (get (flow/inspect running) :nodes) 'orders) :state)))))

(get (flow/why-stuck running) :bottleneck)
;=> price
(get (flow/why-stuck running) :reason)
;=> :slow-consumer
(get (flow/why-stuck running) :explanation)
;=> "orders is blocked putting to price (1/1), price is the slowest: 1 of 1 workers busy"
(close! gate)
(close! inbox)
(await (flow/wait running))
;=> :completed
```

A flow under load is blocked now and then, so a screen should show a diagnosis only when two snapshots in a row give it.

## 8. Testing it

A flow is tested by swapping its ends: a source of known orders, and sinks that keep what they are given.
`flow/with-fixture` takes a map from node ids to replacements, and the graph keeps its shape, so the test
runs the pipeline that will be used. This also makes the test fast and certain, because nothing waits for time:

```lisp
(define (valid? order) (if (> (get order :qty) 0) :ok :rejected))
(define (price order) (assoc order :price (* 10 (get order :qty))))
(define (region order) (get order :region))
(define (pack order) (assoc order :packed true))

(define graph
  (flow fulfilment
    (defaults :buffer 4)
    (orders      (flow/source (list)))
    (check       (flow/split valid? :ports #(:ok :rejected)) :in orders)
    (price       (flow/map price :parallel 4) :in #(check :ok))
    (announce    (flow/mult) :in price)
    (book        (flow/sink (lambda (o) o)) :in announce)
    (by-region   (flow/pub region) :in announce)
    (pack-eu     (flow/map pack) :in #(by-region :eu))
    (pack-us     (flow/map pack) :in #(by-region :us))
    (shipping    (flow/merge) :in pack-eu pack-us)
    (out         (flow/sink (lambda (o) o)) :in shipping)
    (turned-away (flow/sink (lambda (o) o)) :in #(check :rejected))))

(define booked (chan 10))
(define turned (chan 10))

(define under-test
  (flow/with-fixture graph
    {'orders      (list {:id 7 :qty 1 :region :us} {:id 8 :qty -1 :region :us})
     'book        booked
     'turned-away turned
     'out         (lambda (o) o)}))

(empty? (flow/diff graph under-test))
;=> true

(define-async (test)
  (await (flow/run under-test))
  (list (get (poll! booked) :price) (get (poll! turned) :id)))

(await (test))
;=> (10 8)
```

`flow/replace-node` swaps one node, such as the pricing function for one that never fails, and `flow/diff` says that
nothing but that node differs.

## 9. Debugging it

The debugger ([debugging flows](debugging.md#debugging-flows)) stops at a node of a flow, when an item enters it,
whatever the line of the code that is running. Set a breakpoint on the line of the `price` clause in an editor, or a
function breakpoint named `flow:fulfilment/price`, which may use `*` for either part. A condition that reads the item,
such as `(> (get item :qty) 2)`, stops for the orders that satisfy it. The node's locals are `item`, `attempt`, `node`,
`flow` and `stats`, and the Flows scope beside them shows the whole flow, as it was when the program stopped. To stop
only when a node fails, name `flow:fulfilment/price!error`.

With the flow paused (`flow/pause`, or the pause button of the live panel) the adapter's `lispish/flowStep` lets one
order go through one node at a time, or all the way through the flow, which is the way to see what an order becomes
at each step.

## 10. Measuring it

Every running flow reports to the .NET meter `Lispish.Flows`: items in and out of each node, errors, how many workers
are busy, how full each edge is, and how long a call takes ([flow metrics](flow-metrics.md)). The numbers that
`flow/inspect` reports are the same ones. In a run like that of section 4, the pricing node has one error, which was
retried, and has taken two orders in:

```lisp
(define calls (atom 0))
(define (price order)
  (when (and (= (get order :id) 2) (< (swap! calls inc) 2))
    (raise-error "price service busy"))
  order)

(define running
  (flow/start
   (flow priced
     (orders (flow/source (list {:id 1 :qty 2} {:id 2 :qty 3})))
     (price  (flow/map price) :in orders)
     (out    (flow/sink (lambda (o) o)) :in price)
     (on-error price :retry 2 :backoff 1 :then :fail-flow))))

(await (flow/wait running))
;=> :completed
(let (stats (get (flow/%node-stats running) 'price))
  (list (get stats :in) (get stats :out) (get stats :errors)))
;=> (2 2 1)
```

To watch the same numbers on a running program, `dotnet-counters monitor --counters Lispish.Flows --process-id <pid>`
shows `lispish.flow.node.items.in` and the rest, tagged with the flow name, the node and its kind.

## Where next

The [overview](flows-overview.md) lists every page of the programme in reading order. A flow that is slow enough to watch, to run under the
debugger with the live panel, is [`examples/flows/live-demo.lsp`](https://github.com/bittercoder/lispish/blob/main/examples/flows/live-demo.lsp).
