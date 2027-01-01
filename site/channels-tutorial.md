# Tutorial: an order pipeline with channels

Here you'll build a small pipeline that takes orders, rejects the bad ones and prices the rest. You'll write it first
with [channels](channels.md) and [`select`](channel-select.md), then with [channel stages](channel-stages.md).

An order is a map such as `{:id 2 :qty 3 :region :us}`. An order with a quantity of zero or less is rejected. The others
get a `:price`.

## By hand, with channels and select

One `go` block checks the orders and puts each one on `valid` or `rejected`. The script then waits on both with
`select`.

A take returns `nil` once a channel is closed. When that happens, the loop sets the variable to `nil` and waits on a new
channel that never gets a value.

```lisp
(def orders (to-chan (list {:id 1 :qty 2 :region :eu}
                           {:id 2 :qty 3 :region :us}
                           {:id 3 :qty 0 :region :eu})))
(def valid (chan 4))
(def rejected (chan 4))
(defn push! [(a :type (Atom Seq)) (x :type Any)] (swap! a (fn [l] (cons x l))))

(def checker
  (go (doseq-chan [o orders]
        (if (> (get o :qty) 0) (>! valid o) (>! rejected o)))
      (close! valid)
      (close! rejected)))

(defn-async collect []
  (let [ok (atom (list)) bad (atom (list)) v valid r rejected]
    (while (or (some? v) (some? r))
      (select ((<! (?? v (chan))) o (if (some? o) (push! ok (get o :id)) (set! v nil)))
              ((<! (?? r (chan))) o (if (some? o) (push! bad (get o :id)) (set! r nil)))))
    (list (reverse (expect Seq (deref ok))) (reverse (expect Seq (deref bad))))))

(await (collect))
;=> ((1 2) (3))
```

That's a lot of code for one decision. You create, close and watch each channel yourself. If `checker` threw, the two
channels would never close and `collect` would wait forever.

## With stages

`ch/split` does the check and `ch/map` prices the orders on four workers. A stage that fails closes its input and output
with the error, so nothing is left waiting.

The split has a buffer of 4. It can then set rejected orders aside while you're still reading the accepted ones.

```lisp
(defn valid? [(order :type {:id Integer :qty Integer :region Keyword})] (if (> (get order :qty) 0) :ok :rejected))
(defn price [(order :type {:id Integer :qty Integer :region Keyword})] (assoc order :price (* 10 (get order :qty))))

(def ports (->> (to-chan (list {:id 1 :qty 2 :region :eu}
                               {:id 2 :qty 3 :region :us}
                               {:id 3 :qty 0 :region :eu}))
                (ch/split valid? :ports [:ok :rejected] :buffer 4)))

(def priced (->> (expect Chan (get ports :ok))
                 (ch/map price :parallel 4)))

(list (map (fn [o] (get o :price)) (await (ch/into [] priced)))
      (map (fn [o] (get o :id)) (await (ch/into [] (expect Chan (get ports :rejected))))))
;=> ((20 30) (3))
```

The stages create the tasks and channels for you, so you can't see them in the code.

## Where next

- [Channel stages](channel-stages.md) lists every stage and option.
- [Mult and pub](channel-broadcast.md) copy one channel to many.
- [Channels and .NET](channels-dotnet.md) connects channels to `System.Threading.Channels`.
