# Snapshot isolation

With *snapshot isolation*, a [transaction](transactions.md) reads every tref as it was when the transaction began, and
checks only the trefs it changes when it commits. Others can change what it only reads without making it run again.

```lisp
(def (tea :type (TRef Integer)) (tref 50))
(def (coffee :type (TRef Integer)) (tref 30))

(dosync :isolation :snapshot
  (+ @tea @coffee))
;=> 80
```

Use it for a report that reads many trefs while other code keeps changing them. A transaction like that only reads, so
it doesn't have to start over each time someone else commits. New in 0.6.7.

## Old values

Lispish keeps the values a tref had before, while a snapshot transaction is running. A tref keeps up to 64 of them. They're
dropped when the last snapshot ends. A snapshot that has fallen further behind runs again.

## Write skew

The default is `:serializable`: transactions behave as if they ran one at a time. Snapshot isolation gives that up. Two
transactions can each read what the other changes, and both commit.

Say two doctors are on call, and at least one has to stay. Each runs this to go home:

```lisp
(def alice (tref true))
(def bob (tref true))

(defn go-home [(me :type (TRef Boolean)) (other :type (TRef Boolean))] :returns Any
  (dosync :isolation :snapshot
    (when @other
      (reset! me false))))

(go-home alice bob)
(go-home bob alice)
(list @alice @bob)
;=> (false true)
```

One after the other, this is safe: Alice goes and Bob stays. If the two run at the same time, each can see the other
still on call, and both go home. A [validator](transactions.md#validators-and-watches) can't prevent it, because it reads
the same old values.

To have a tref that you only read checked too, write it back with `(swap! other identity)`. Or leave out `:isolation`.

## Which to use

Leave the option out unless you've found a transaction that runs again because of trefs it only reads.
[`tref-conflicts`](transaction-commute.md#finding-the-trefs-that-collide) helps you find one.

`dosync-async` takes the same option. A `dosync` inside another joins it, so the outer one decides which isolation both
get. A `dosync` that asks for `:serializable` inside a snapshot transaction is an error, because it couldn't have it.

```lisp
(def total (tref 5))

(await (dosync-async :isolation :snapshot @total))
;=> 5
```
