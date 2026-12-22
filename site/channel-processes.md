# Channels and processes

[Processes](processes.md) can use [channels](channels.md) as well as their mailboxes. A process that waits on a channel
lets other processes run in the meantime.

The [sharing check](process-sharing.md) treats a channel as immutable. You can pass one to `spawn`, capture it or send
it.

```lisp
(define lines (chan))
(define done (chan 3))

(define worker
  (spawn (async-lambda ()
           (doseq-chan (line lines)
             (>! done (str line "!"))))))

(await (go (doseq (x '("a" "b" "c")) (>! lines x))
           (close! lines)))
(await (wait-exit worker))
(list (poll! done) (poll! done) (poll! done))
;=> ("a!" "b!" "c!")
```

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

## Sharing a channel

### Asking with a channel

You can send a channel in a message, so a request can carry the channel for its answer. The sender then takes the
answer from that channel and doesn't need `call`. With `select`, it can wait for several answers, or for an answer and
a timeout.

```lisp
(sharing-check :strict)
(defserver numbers
  (init () 0)
  (tell (list :next reply) n (do (>! reply (+ n 1)) (noreply (+ n 1)))))

(define server (spawn numbers))
(define reply (chan 2))
(tell server (list :next reply))
(tell server (list :next reply))
(await (go (list (<! reply) (<! reply))))
;=> (1 2)
```

### A pool of workers

Processes that take from the same channel share the work, and each value goes to only one of them. A
[supervisor](supervisors.md) can restart a worker that crashes, which keeps the pool going.

The job a worker was doing when it crashed is lost. If a job matters, keep a record of it until it's done.

```lisp
(define jobs (chan 4))
(define done (chan 10))

(define-async (pool-worker id)
  (doseq-chan (job jobs)
    (>! done (* job job))))

(define pool
  (spawn supervisor :one-for-one
         (list (transient (child :w1 pool-worker 1))
               (transient (child :w2 pool-worker 2)))))

(await (onto-chan! jobs '(1 2 3 4 5 6)))
(await (go (sort (list (<! done) (<! done) (<! done) (<! done) (<! done) (<! done)))))
;=> (1 4 9 16 25 36)
```

## When a process ends

When a process ends, every `chan-take`, `chan-put`, `alts` or `select` it started is withdrawn. That includes `<!` and
`>!`. It doesn't matter how the process ends: exit, kill, a crash or a linked exit.

A withdrawn operation leaves the channel's queue, so it can't swallow a later value, and the pending counts in
[`chan-info`](channel-functions.md#looking-inside) go down. If a take had already received a value when the process
ended, that value is lost, as a message sent to the process would be.

A task created in a process is cancelled when the process ends, even if another process holds it. Share the channel,
not the task. The [.NET adapters](channels-dotnet.md) use their own cancellation tokens.
