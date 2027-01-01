# Tutorial: an order pipeline as a flow

Here you'll write the pipeline of the [channels tutorial](channels-tutorial.md) as a [flow](flows.md). Then you'll run,
draw, test and watch it.

An order is a map such as `{:id 2 :qty 3 :region :us}`. An order with a quantity of zero or less is rejected. The others
get a `:price`, are booked in a ledger and are packed in the warehouse of their region, `:eu` or `:us`.

## The flow

The channels tutorial used `ch/split` and `ch/map`. Here they're the nodes `flow/split` and `flow/map`. The flow
makes the channels between them. These nodes are new:

- `announce` is a `mult`. It gives every priced order to both `book` and `by-region`.
- `by-region` is a `pub`. It sends each order to whoever reads its region, such as `[by-region :eu]`.
- `shipping` is a `merge` of the two packers.

`(deftype Order ...)` gives a name to what an order holds: its keys and their types. A function that takes an order
declares it with `:type Order`.

```lisp
(deftype Order {:id Integer :qty Integer :region Keyword})
(defn valid? [(order :type Order)] (if (> (get order :qty) 0) :ok :rejected))
(defn price [(order :type Order)] (assoc order :price (* 10 (get order :qty))))
(defn region [(order :type Order)] (get order :region))
(defn pack [(order :type Order)] (assoc order :packed true))

(def rejects (chan 10))
(def shipped (chan 10))
(def ledger (chan 10))

(flow fulfilment
  (defaults :buffer 4)
  (orders      (flow/source (list {:id 1 :qty 2 :region :eu}
                                  {:id 2 :qty 3 :region :us}
                                  {:id 3 :qty 0 :region :eu})))
  (check       (flow/split valid? :ports [:ok :rejected]) :in orders)
  (price       (flow/map price :parallel 4) :in [check :ok])
  (announce    (flow/mult) :in price)
  (book        (flow/sink ledger :close-sink true) :in announce)
  (by-region   (flow/pub region) :in announce)
  (pack-eu     (flow/map pack) :in [by-region :eu])
  (pack-us     (flow/map pack) :in [by-region :us])
  (shipping    (flow/merge) :in pack-eu pack-us)
  (out         (flow/sink shipped :close-sink true) :in shipping)
  (turned-away (flow/sink rejects :close-sink true) :in [check :rejected]))

(get fulfilment :order)
;=> [orders check price announce book by-region pack-eu pack-us shipping out turned-away]
```

Nothing has run yet. `(defaults :buffer 4)` sets the buffer of every edge, which is how far a producer can get ahead.

## Running it

Real price services fail now and then. Here the price of order 2 fails on its first call. The `on-error` clause
[retries it](flows-running.md#when-a-node-fails) up to twice, a millisecond apart. The flow fails if it still throws.

```lisp
(def calls (atom 0))
(deftype Order {:id Integer :qty Integer :region Keyword})
(defn valid? [(order :type Order)] (if (> (get order :qty) 0) :ok :rejected))
(defn price [(order :type Order)]
  (when (and (= (get order :id) 2) (< (swap! calls inc) 2))
    (raise-error "price service busy"))
  (assoc order :price (* 10 (get order :qty))))
(defn region [(order :type Order)] (get order :region))
(defn pack [(order :type Order)] (assoc order :packed true))

(def rejects (chan 10))
(def shipped (chan 10))
(def ledger (chan 10))

(flow fulfilment
  (defaults :buffer 4)
  (orders      (flow/source (list {:id 1 :qty 2 :region :eu}
                                  {:id 2 :qty 3 :region :us}
                                  {:id 3 :qty 0 :region :eu})))
  (check       (flow/split valid? :ports [:ok :rejected]) :in orders)
  (price       (flow/map price :parallel 4) :in [check :ok])
  (announce    (flow/mult) :in price)
  (book        (flow/sink ledger :close-sink true) :in announce)
  (by-region   (flow/pub region) :in announce)
  (pack-eu     (flow/map pack) :in [by-region :eu])
  (pack-us     (flow/map pack) :in [by-region :us])
  (shipping    (flow/merge) :in pack-eu pack-us)
  (out         (flow/sink shipped :close-sink true) :in shipping)
  (turned-away (flow/sink rejects :close-sink true) :in [check :rejected])
  (on-error price :retry 2 :backoff 1 :then :fail-flow))

(defn-async ids [(orders :type Chan)]
  (sort (map (fn [o] (get o :id)) (await (ch/into [] orders)))))

(def running (flow/start fulfilment))
(await (flow/wait running))
;=> :completed
(list (await (ids shipped)) (await (ids ledger)) (await (ids rejects)))
;=> ((1 2) (1 2) (3))
(get (get (get (flow/inspect running) :nodes) 'price) :errors)
;=> 1
```

The failed call counts as an error of the `price` node, although the retry succeeded. The packers run at the same time, so
the order of `shipped` isn't fixed, and the example sorts by id.

## Drawing it

You can draw a flow without running it. `flow/->mermaid` returns the diagram as text, and `show-mermaid` draws it.

```lisp
(deftype Order {:id Integer :qty Integer :region Keyword})
(defn valid? [(order :type Order)] (if (> (get order :qty) 0) :ok :rejected))
(defn region [(order :type Order)] (get order :region))
(defn price [(order :type Order)] order)
(defn pack [(order :type Order)] order)

(flow fulfilment
  (orders      (flow/source (list)))
  (check       (flow/split valid? :ports [:ok :rejected]) :in orders)
  (price       (flow/map price :parallel 4) :in [check :ok])
  (announce    (flow/mult) :in price)
  (book        (flow/sink (fn [o] o)) :in announce)
  (by-region   (flow/pub region) :in announce)
  (pack-eu     (flow/map pack) :in [by-region :eu])
  (pack-us     (flow/map pack) :in [by-region :us])
  (shipping    (flow/merge) :in pack-eu pack-us)
  (out         (flow/sink (fn [o] o)) :in shipping)
  (turned-away (flow/sink (fn [o] o)) :in [check :rejected]))

(show-mermaid (flow/->mermaid fulfilment))
```

The source has rounded ends, the split and the pub are diamonds and the mult is a hexagon. The merge is a circle, and
sinks have double sides. [Drawing a flow](flow-render.md#one-graph-every-way) covers the other formats.

## Testing it

To test the flow, give it known orders and keep what comes out. [`flow/with-fixture`](flows-changing.md#testing-with-the-ends-swapped)
swaps the source and sinks. The rest of the pipeline is the real one.

```lisp
(deftype Order {:id Integer :qty Integer :region Keyword})
(defn valid? [(order :type Order)] (if (> (get order :qty) 0) :ok :rejected))
(defn price [(order :type Order)] (assoc order :price (* 10 (get order :qty))))
(defn region [(order :type Order)] (get order :region))
(defn pack [(order :type Order)] (assoc order :packed true))

(flow fulfilment
  (orders      (flow/source (list)))
  (check       (flow/split valid? :ports [:ok :rejected]) :in orders)
  (price       (flow/map price :parallel 4) :in [check :ok])
  (announce    (flow/mult) :in price)
  (book        (flow/sink (fn [o] o)) :in announce)
  (by-region   (flow/pub region) :in announce)
  (pack-eu     (flow/map pack) :in [by-region :eu])
  (pack-us     (flow/map pack) :in [by-region :us])
  (shipping    (flow/merge) :in pack-eu pack-us)
  (out         (flow/sink (fn [o] o)) :in shipping)
  (turned-away (flow/sink (fn [o] o)) :in [check :rejected]))

(def booked (chan 10))
(def turned (chan 10))

(def under-test
  (flow/with-fixture fulfilment
    {'orders      (list {:id 7 :qty 1 :region :us} {:id 8 :qty -1 :region :us})
     'book        booked
     'turned-away turned}))

(await (flow/run under-test))
(list (get (poll! booked) :price) (get (poll! turned) :id))
;=> (10 8)
```

## Watching it

`watch` draws a running flow and keeps [the drawing up to date](flows-watching.md#keeping-a-view-up-to-date). Each node
shows its state and each edge shows how full it is. This example holds the price step at a gate, so there's time to look.

```lisp
(def gate (promise-chan))
(def inbox (chan 10))
(defn-async wait-for [(pred :type Function)] (while (not= true (pred)) (<! (timeout 5))))
(defn-async price [(order :type Integer)] (<! gate) order)

(def running
  (flow/start
   (flow stuck
     (defaults :buffer 1)
     (orders (flow/source inbox))
     (price  (flow/map price) :in orders)
     (out    (flow/sink (fn [o] o)) :in price))))

(def handle (watch running :every 100))
(await (onto-chan! inbox (range 6) :keep-open))
(await (wait-for (fn [] (= :blocked-on-put (get (get (get (flow/inspect running) :nodes) 'orders) :state)))))
(await (wait-for (fn [] (= :running (get (get (get (flow/inspect running) :nodes) 'price) :state)))))
(await (wait-for (fn [] (= 1 (nth 0 (get (get (get (flow/inspect running) :nodes) 'price) :workers))))))

(get (flow/why-stuck running) :explanation)
;=> "orders is blocked putting to price (1/1), price is the slowest: 1 of 1 workers busy"
(close! gate)
(close! inbox)
(await (flow/wait running))
;=> :completed
(stop-watch handle)
```

[`flow/why-stuck`](flows-watching.md#finding-what-holds-a-flow-up) names the bottleneck: `price` can't take orders as fast
as they arrive.

### In a debugger or a dashboard

In VS Code, [break on the `price` node](debugging-flows.md#breakpoints-in-flows) or
[step one order at a time](debugging-flows.md#stepping-items). The [live flows panel](live-flows.md) draws the flow while
it runs.

For a dashboard, every running flow reports [metrics](flow-metrics.md) to the .NET meter `Lispish.Flows`.

The [flows overview](flows-overview.md) lists every page about flows. To watch a slower flow, run
[`examples/flows/live-demo.lsp`](https://github.com/bittercoder/lispish/blob/main/examples/flows/live-demo.lsp).
