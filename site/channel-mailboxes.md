# Connecting channels and mailboxes

`forward` moves values from a [channel](channels.md) to a [process](processes.md)'s mailbox. `mailbox->chan` moves
messages from a mailbox to a channel. Use them when one part of a program sends messages and another uses channels.

## From a channel to a mailbox

`(forward ch pid)` starts a pump and returns its pid. A pump is a process that takes each value from the channel and
sends it to `pid`. If you call `forward` from a process, the pump is linked to that process.

```lisp
(define lines (chan 3))
(define printer
  (spawn (async-lambda ()
           (receive "a" (println "got a")
                    (after 1000 nil))
           (receive "b" (println "got b")
                    (after 1000 nil)))))

(define pump (forward lines printer))
(await (onto-chan! lines '("a" "b")))
(await (wait-exit printer))
(await (wait-exit pump))
;out> got a
;out> got b
;=> :normal
```

The pump ends with the reason `:normal` when any of these happens:

- the channel is closed
- the target process ends
- the process that started the pump ends
- you call `(stop-forward pump)`

After it ends, it takes nothing more from the channel.

With `:tell true`, values are sent with `tell`, so a [server](servers.md) receives them in a `tell` clause. With
`:on-close true`, the target receives `(:channel-closed ch)` when the channel closes without an error.

If the channel is closed with an error, the target receives `(:channel-error ch message)` and the pump ends. With
`:on-error :exit`, the pump ends with the reason `(:channel-error message)` instead. A linked owner then gets that exit
signal.

## From a mailbox to a channel

`(mailbox->chan tags size)` creates a channel that receives the current process's messages as they arrive. You call it
inside a process. It lets `select` wait for a channel and the mailbox at the same time.

```lisp
(define work (chan))
(define ready (chan 1))
(define worker
  (spawn (async-lambda ()
           (let (control (mailbox->chan :stop))
             (>! ready :ready)
             (println (select ((<! work) job (list :job job))
                              ((<! control) m (list :told m))))
             (println (select ((<! work) job (list :job job))
                              ((<! control) m (list :told m))))))))

(await (go (<! ready)))
(await (go (>! work 7)))
(send worker (list :stop :now))
(await (wait-exit worker))
;out> (:job 7)
;out> (:told (:stop :now))
;=> :normal
```

A message has a tag if it is that keyword, or a list that starts with it. `tags` is a keyword or a collection of
keywords. To take every message, leave it out, or pass `nil` if you want to give a size.

The channel holds `size` messages, 16 by default. A message stays in the mailbox for `receive` if the channel is full,
or if the message has none of the tags. The channel is closed when the process ends.

Messages that are already in the mailbox and have a tag go on the channel first, in order. Tags can't be functions,
because they're checked as each message is sent.

`mailbox->chan` matches tags only. It doesn't match patterns.
