# Tutorial: an order pipeline with channels

This page builds a small program from start to finish: a pipeline that takes orders, turns away the bad ones and prices
the rest. It is built twice, first with channels and `select` by hand, then with the `ch/` stages, which do the same
plumbing for you. Every example runs by itself, and the checks on this page run them, so what is shown is what happens.

The pages that this one draws on are [channels](channels.md), [channel stages](channel-stages.md) and
[mult and pub](channel-broadcast.md).

An order is a map, `{:id 2 :qty 3 :region :us}`. Orders with a quantity of zero or less are rejected. The others get a
`:price`.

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

Each stage is a running task with channels that nobody sees, which is the price of the plumbing being done for you: the
shape of a program like this is found by reading it.

## Where next

[Channels](channels.md) covers buffers and closing, [choosing between channels](channel-select.md) covers timeouts and `alts`, [channel stages](channel-stages.md) every stage
with its options, [mult and pub](channel-broadcast.md) copying one channel to many, and
[channels and .NET](channels-dotnet.md) the meeting with `System.Threading.Channels`.
