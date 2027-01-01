# Concurrency

Lispish is built for programs that do many things at once. Its lists, vectors, maps and sets are immutable, so you can
hand them to other code without locks or copies. For state that changes there are atoms, transactions and processes. For
data on the move there are channels and flows.

You don't need all of these at once. Start with [changing things](#when-things-need-to-change) if parts of your program
share a value. Start with [tasks and processes](#tasks-and-processes) if you're waiting on files or HTTP. Come back for
[pipelines](#pipelines) when work happens in steps.

## Immutable by default

`assoc` and `conj` return a new [collection](collections.md) and leave the original as it was. A value that one task is
reading can't change under it.

```lisp
(def menu {"tea" 3})
(def dearer (assoc menu "tea" 4))

(list (get menu "tea") (get dearer "tea"))
;=> (3 4)
```

[Data frames](data-frames.md) never change either. You can load a table once and have several processes each work out
something different from it.

Some .NET objects can change, such as `mutable-dict`. Lispish [warns you](process-sharing.md#the-sharing-check) if you
share one with a new process, even when it's inside a list or a frame.

## When things need to change

Sometimes parts of your program need to share something that changes, like a visit counter or a bank balance. You don't
have to manage any locks. Pick the tool that fits what you're keeping.

**Just one value?** Use an [atom](atoms.md). `swap!` updates it with your function, and no update gets lost.

```lisp
(def visits (atom 0))
(swap! visits inc)
;=> 1
```

**A few values that have to stay in step?** Use [trefs](transactions.md), and change them inside `dosync`. Either all the
changes happen or none of them do, so money can't leave one account without arriving in the other.

```lisp
(def checking (tref 100))
(def savings (tref 0))

(dosync
  (swap! checking - 30)
  (swap! savings + 30))

(list @checking @savings)
;=> (70 30)
```

A transaction can also [wait](transaction-waiting.md) until there's enough money, or give up after a while. For jobs to
hand out or a limit on how much runs at once, there's a [queue and a semaphore](transaction-queues.md).

**An update you don't want to wait for?** Send it to an [agent](atoms.md#agents). It runs your updates one at a time in
the background.

**Something with its own rules, like a shopping cart?** Put it in a [server](servers.md). It handles one message at a
time, and a [supervisor](supervisors.md) can restart it if it fails.

## Pipelines

When work happens in steps, give each step a [channel stage](channel-stages.md) and chain them with `->>`. A step that's
ahead waits for the next one to catch up, so work doesn't pile up.

```lisp
(await (ch/into [] (->> (to-chan (range 1 10))
                        (ch/filter odd?)
                        (ch/map (fn [(x :type Integer)] (* x x))))))
;=> [1 9 25 49 81]
```

A stage can also do several items at once and retry one that fails:

```lisp
(defn-async price [item]
  (<! (timeout 10))   ; stands in for a slow call
  (get {"tea" 3 "coffee" 4 "cake" 5} item))

(await (ch/reduce + 0
         (->> (to-chan ["tea" "coffee" "cake"])
              (ch/map price :parallel 3 :retry 2))))
;=> 12
```

This looks up three prices at once, retries a lookup that fails, and adds up the results.

A [flow](flows-overview.md) is a pipeline written down as data. You can check it, draw it, test it and watch it run. To
move values around yourself, use [channels](channels.md) directly.

## Tasks and processes

[`await`](async.md) waits for a .NET task without blocking the thread. Use it for files, HTTP and the other .NET APIs
that return tasks.

A [process](processes.md) runs on its own and receives messages in a mailbox, as in Erlang. Use one for something that
lives on its own, such as a connection or a worker. [Actors](actors.md) explains the idea.
