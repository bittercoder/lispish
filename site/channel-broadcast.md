# Sending to many: mult and pub

A channel gives each value to one taker. `ch/mult` and `ch/pub` copy the values of one channel to many.

- A **mult** gives every item to all of its **taps**.
- A **pub** gives each item to the subscribers of its **topic**, which is `(key-fn item)`.

Both take over the source channel: they take from it for as long as it is open. When the source closes, the taps and
subscriptions close with it, and if it was closed with an error (`(close! ch error)`) they close with that error, so
their takers see it after draining. If routing fails (the key function of a pub throws, say), the source is closed with
that error too, so a producer does not wait on a channel nobody takes from.

## mult

`(ch/mult source)` makes a mult. `(ch/tap mult)` adds a tap and gives its channel. A tap sees only the items taken
after it was added, and an item taken while there are no taps is dropped.

```lisp
(define source (chan))
(define m (ch/mult source))
(define a (ch/tap m :buffer 3))
(define b (ch/tap m :buffer 3))
(await (go (doseq (x '(1 2 3)) (>! source x))))
(close! source)
(await (go (list (doseq-chan (x a) x) (<! b) (<! b) (<! b))))
;=> (nil 1 2 3)
```

The mult puts an item to every tap at once and takes the next item only when every tap has accepted it. So a tap that
is not ready holds back the source and all the other taps. Give a tap a buffer, `:buffer n`, to let it fall behind by
up to `n` items, or `:overflow :slide` or `:overflow :drop` to let it lose items instead of holding the others back.

| Call | What it does |
|------|--------------|
| `(ch/tap mult)` | a new tap, a rendezvous channel |
| `(ch/tap mult :buffer n)` | a tap with a buffer of `n` |
| `(ch/tap mult :buffer n :overflow :slide)` | a sliding (or `:drop` for dropping) tap, with a buffer of at least 1 |
| `(ch/tap mult ch)` | uses the channel `ch` as the tap (its own buffer applies, so `:buffer` and `:overflow` are errors) |
| `(ch/tap mult ... :keep-open)` | the tap is not closed when the source closes |
| `(ch/untap mult ch)` | removes the tap, without closing it. A put it was holding up is given up |
| `(ch/untap-all mult)` | removes every tap |

A tap that is closed by its taker is removed when the next item cannot be put to it. A tap added after the source has
closed is closed at once.

## pub

`(ch/pub key-fn source)` makes a pub. `(ch/sub pub topic)` subscribes to a topic and gives the channel, and several
subscribers to one topic each get a copy. It has the options of a tap.

```lisp
(define source (chan))
(define p (ch/pub (lambda (n) (if (odd? n) :odd :even)) source))
(define odds (ch/sub p :odd :buffer 4))
(define evens (ch/sub p :even :buffer 4))
(define everything-else (ch/sub p :other :buffer 4))
(await (go (doseq (x '(1 2 3 4)) (>! source x))))
; The last put can finish before the pub has routed the item, so take from the subscribers rather than poll.
(await (go (list (<! odds) (<! evens) (<! odds) (<! evens) (poll! everything-else))))
;=> (1 2 3 4 nil)
```

An item whose topic has no subscriber when it arrives goes to the subscribers of the topic `:other`, and otherwise is dropped and
counted (as is an item whose subscribers all turned out to be closed): `(ch/dropped pub)`. As with a mult, a subscriber that is not ready holds back the source.

```text
(ch/pub key-fn [:buffer-fn f] [:ports topics] source)
```

`:buffer-fn` is a function from a topic to the buffer of the channels `ch/sub` makes for it (so a busy topic can be
buffered more), and `:buffer` on `ch/sub` wins over it. `:ports` lists the topics, and `ch/sub` of any other topic
(except `:other`) is an error, which catches a misspelt topic.

| Call | What it does |
|------|--------------|
| `(ch/sub pub topic ...)` | a subscription, with the options of `ch/tap` |
| `(ch/unsub pub topic ch)` | ends one subscription, without closing it |
| `(ch/unsub-all pub)`, `(ch/unsub-all pub topic)` | ends all of them, or those of one topic |
| `(ch/dropped pub)` | how many items had no subscriber |

## In a flow

`flow/mult` and `flow/pub` describe the same nodes, and the stage table holds their runners for `flow/start`:
`((get (flow/stage :mult) :run) node source taps)` with the output channels as a vector, and
`((get (flow/stage :pub) :run) node source topics)` with a map from topic to a vector of channels. Each gives the mult
or pub.
