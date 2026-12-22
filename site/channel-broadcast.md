# Sending to many: mult and pub

`ch/mult` and `ch/pub` copy the values of one [channel](channels.md) to many. A channel on its own gives each value to
only one taker.

- A **mult** gives every item to all of its **taps**.
- A **pub** gives each item to the subscribers of its **topic**. The topic is `(key-fn item)`.

Both take from the source channel for as long as it's open. When the source closes, the taps and subscriptions close
too. If the source was closed with an error, `(close! ch error)`, their takers get that error once they've taken what's
left.

If routing fails, for example because a pub's key function throws, the source is closed with that error. Producers
then stop waiting on it.

## mult

`(ch/mult source)` creates a mult. `(ch/tap mult)` adds a tap and returns its channel. A tap gets only the items taken
after it was added. An item taken while there are no taps is dropped.

```lisp
(define source (chan))
(define m (ch/mult source))
(define a (ch/tap m :buffer 3))
(define b (ch/tap m :buffer 3))
(doseq (x '(1 2 3)) (>! source x))
(close! source)
(list (<! a) (<! a) (<! b) (<! b))
;=> (1 2 1 2)
```

The mult puts an item on every tap at once. It takes the next item only when every tap has accepted this one. A tap
that isn't ready holds back the source and all the other taps.

Give a tap `:buffer n` to let it fall behind by up to `n` items. Use `:overflow :slide` or `:overflow :drop` to let it
lose items instead.

| Call | What it does |
|------|--------------|
| `(ch/tap mult)` | adds a tap with no buffer |
| `(ch/tap mult :buffer n)` | adds a tap with a buffer of `n` |
| `(ch/tap mult :overflow :slide)` | adds a sliding tap, or a dropping one with `:drop`. The buffer is at least 1 |
| `(ch/tap mult ch)` | uses `ch` as the tap. `:buffer` and `:overflow` are errors |
| `(ch/tap mult :keep-open)` | leaves the tap open when the source closes |
| `(ch/untap mult ch)` | removes the tap without closing it, and gives up a put waiting on it |
| `(ch/untap-all mult)` | removes every tap |

If a taker closes its tap, the mult removes it at the next item. A tap added after the source has closed is closed at
once, unless it has `:keep-open`.

## pub

`(ch/pub key-fn source)` creates a pub. `(ch/sub pub topic)` subscribes to a topic and returns a channel. Several
subscribers to one topic each get a copy.

```lisp
(define source (chan))
(define p (ch/pub (lambda (n) (if (odd? n) :odd :even)) source))
(define odds (ch/sub p :odd :buffer 4))
(define evens (ch/sub p :even :buffer 4))
(define everything-else (ch/sub p :other :buffer 4))
(doseq (x '(1 2 3 4)) (>! source x))

; The last put can finish before the pub has routed the item, so take rather than poll
(list (<! odds) (<! evens) (<! odds) (<! evens) (poll! everything-else))
;=> (1 2 3 4 nil)
```

An item whose topic has no subscriber goes to the subscribers of the topic `:other`. With none of those, it's dropped
and counted. An item is also counted if all its subscribers have closed their channels.

`(ch/dropped pub)` returns the count. As with a mult, a subscriber that isn't ready holds back the source.

`ch/sub` takes the same arguments as `ch/tap`, after the topic. `ch/unsub` ends one subscription, and `ch/unsub-all`
ends those of one topic or of all topics. Neither closes the channels.

The full form of `ch/pub` takes its options before the source.

```text
(ch/pub key-fn [:buffer-fn f] [:ports topics] source)
```

`:buffer-fn` is a function from a topic to the buffer size of its subscriptions, so you can buffer a busy topic more.
`:buffer` on `ch/sub` overrides it.

`:ports` lists the topics. `ch/sub` of any other topic, except `:other`, throws, which catches a misspelt topic.
