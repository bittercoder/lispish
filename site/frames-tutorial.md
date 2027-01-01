# Tutorial: from orders to a live chart

Here you'll take a few orders from a fruit shop, add the prices, total them and draw a chart. Then you'll keep the totals
up to date as orders arrive, and work with a file that's too big to load.

## Read the orders

The orders start as CSV text. [`f/parse-csv`](frames-files.md) makes a [frame](data-frames.md) from it, and returning the
frame draws it.

```lisp
(require lispish.frames :as f)

(f/parse-csv "order,fruit,units
1,apple,3
2,pear,1
3,apple,
4,fig,5
5,apple,2
6,pear,0")
```

`order` and `units` are integers. Order 3 has no number of units, so that value is `nil`.

## Add the prices

Orders 3 and 6 aren't sales, so [`f/where`](frames-selecting.md) drops them. A comparison with `nil` is `false`, which
takes care of order 3. The prices are in a second frame, and [`f/join`](frames-joining.md) matches them by fruit.

```lisp
(require lispish.frames :as f)
(def orders (f/columns :order [1 2 3 4 5 6]
                       :fruit ["apple" "pear" "apple" "fig" "apple" "pear"]
                       :units [3 1 nil 5 2 0]))
(def prices (f/columns :fruit ["apple" "pear" "fig"]
                       :price [0.50M 0.75M 0.20M]))

(-> orders
    (f/where (> :units 0))
    (f/join prices :on :fruit)
    (f/with :total (* :units :price)))
```

## Draw the totals

[`f/group-by` and `f/agg`](frames-grouping.md) make one row for each fruit, and [`f/bar`](frames-charts.md) draws those
rows. Hover over a bar to read its value.

```lisp
(require lispish.frames :as f)
(def sales (f/columns :fruit ["apple" "pear" "fig" "apple"]
                      :total [1.50M 0.75M 1.00M 1.00M]))

(def takings
  (-> sales
      (f/group-by :fruit)
      (f/agg :total (sum :total))
      (f/sort-by (desc :total))))

(f/bar takings :x :fruit :y :total :title "Takings by fruit" :height 260)
```

## Orders as they arrive

Real orders turn up one at a time, here on a [channel](channels.md). [`f/batch`](frames-channels.md#batches) groups them
into small frames. Each frame is added to the totals, and the chart is redrawn in place. A value that comes off a channel has no known
type, so `(expect Frame batch)` checks that it's a frame.

```lisp
(require lispish.frames :as f)
(def orders (to-chan (list {:fruit "apple" :units 3} {:fruit "pear" :units 1}
                           {:fruit "fig" :units 5} {:fruit "apple" :units 2})))
(defn totals [(frame :type Frame)] (f/agg (f/group-by frame :fruit) :units (sum :units)))

(def seen (atom (f/columns)))
(doseq-chan [batch (f/batch 2 orders)]
  (let [now (swap! seen (fn [so-far] (totals (f/append so-far (expect Frame batch)))))]
    (display! (update-display "sold" (f/bar now :x :fruit :y :units :height 260)))))
```

### Cleaning in a flow

The steps can also be nodes of a [flow](flows-overview.md). Batches of orders pass from node to node, and the results are
collected into one frame.

```lisp
(require lispish.frames :as f)
(def orders (f/columns :fruit ["apple" "pear" "apple" "fig"] :units [3 1 nil 5]))
(def prices (f/columns :fruit ["apple" "pear" "fig"] :price [0.50M 0.75M 0.20M]))

(def out (chan))
(def priced (f/from-chan out))

(flow till
  (parts (flow/source (f/batch 2 orders)))
  (clean (flow/map (fn [part] (f/where part (> :units 0)))) :in parts)
  (price (flow/map (fn [part] (f/join part prices :on :fruit))) :in clean)
  (done  (flow/sink out :close-sink true) :in price))

(await (flow/run till))
(await priced)
```

### Totals kept by a process

A [server](servers.md) can hold the totals, and several parts of a program can report to it. A frame never changes,
so sending one in a message is [safe and cheap](process-sharing.md).

```lisp
(require lispish.frames :as f)
(defn totals [(frame :type Frame)] (f/agg (f/group-by frame :fruit) :units (sum :units)))

(defserver shop
  (init [] (f/columns))
  (tell (list :sold batch) seen (noreply (totals (f/append seen batch))))
  (call :totals seen (reply seen seen)))

(def s (spawn shop))
(tell s (list :sold (f/columns :fruit ["apple" "pear"] :units [3 1])))
(tell s (list :sold (f/columns :fruit ["apple"] :units [2])))
(await (call s :totals))
```

## A file too big to load

For a large file, start a [lazy plan](frames-lazy.md) with `f/scan` and write the same steps. Nothing is read until you
run it. [`f/sink`](frames-streaming.md) runs it a batch of rows at a time, and `f/explain` shows what it will do.

```lisp
(require lispish.frames :as f)
(f/write (f/columns :fruit ["apple" "pear" "apple" "fig"] :units [3 1 nil 5]
                    :note ["" "gift" "" ""])
         "orders.csv")

(-> (f/scan "orders.csv")
    (f/where (> :units 0))
    (f/group-by :fruit)
    (f/agg :units (sum :units))
    (f/explain)
    (f/sink "totals.csv"))
;out> scan "orders.csv", reading 2 of 3 columns: :fruit :units
;out> where (> :units 0)
;out> group-by :fruit
;out> agg :units (sum :units)  ; holds a row for each group
;=> 3
```

The `note` column is never read into the frame. To chart a plan, pass it to `f/bar` in place of a frame.

If you'd rather write SQL, or your data is in Parquet or Arrow files, [`lispish.duck`](frames-duckdb.md) reads them and
returns frames.
