# When a process ends

A process ends when its function returns or throws, or when a signal ends it. Other processes carry on, and you choose
which of them hear about it.

## Ending

`(exit-reason pid)` is `nil` while the process runs. Then it's `:normal`, `(:error message)` if the function threw, or the
reason from an exit signal.

```lisp
(define bad (spawn (async-lambda () (throw (new System.InvalidOperationException "oops")))))

(define reason (await (wait-exit bad)))
(list (first reason) (process-alive? bad))
;=> (:error false)
;error> Process #<pid 1> crashed
```

A crash is written to standard error. A host program can set `Evaluator.ProcessCrashed` to handle it instead. `send`
to a process that has ended does nothing.

`(exit reason)` ends the process that runs it, with that reason. It isn't reported as a crash.

## Links

A *link* joins two processes, so that a failure in one ends the other. `(link pid)` links the current process to
another. `(spawn-link function argument...)` starts a process that's already linked.

When a process ends for any reason but `:normal`, the processes linked to it end with the same reason. So do the
processes linked to those.

```lisp
(define parent
  (spawn (async-lambda ()
           (spawn-link (async-lambda () (throw (new System.InvalidOperationException "oops"))))
           (receive :never nil))))

(first (await (wait-exit parent)))
;=> :error
;error> Process #<pid 2> crashed
```

`(unlink pid)` removes a link.

## Exit signals

A linked process that ends sends an *exit signal*. After `(trap-exit true)`, a process receives signals as messages,
`(:exit pid reason)`, including `:normal` ones. A [supervisor](supervisors.md) uses this to restart its children.

```lisp
(define boss
  (spawn (async-lambda ()
           (trap-exit true)
           (spawn-link (async-lambda () (exit :tired)))
           (receive (list :exit from reason)
                    (println "the child ended:" reason)))))

(await (wait-exit boss))
;out> the child ended: :tired
;=> :normal
```

`(exit pid reason)` sends a signal yourself. It ends the other process, unless that process traps exits or the reason
is `:normal`. The reason `:kill` ends it even if it traps exits, and it ends as `:killed`.

```lisp
(define sleeper (spawn (async-lambda () (receive :never nil))))

(exit sleeper :shutdown)
(await (wait-exit sleeper))
;=> :shutdown
```

A signal ends a waiting process at once. A busy process gives way at its next `await`. If its function returns before
then, it ends as `:normal`, except after `:kill`.

A `try` can't catch the end of its process, but its `finally` runs.

## Monitors

A *monitor* tells one process when another ends, and doesn't end it. `(monitor pid)` returns a *ref*, which identifies
the monitor. The message is `(:down ref pid reason)`, with the reason `:noproc` if the process had already ended.

`(spawn-monitor function argument...)` starts a monitored process and returns `(pid ref)`. `(demonitor ref)` stops the
monitor, and `ref?` returns `true` for a ref.

```lisp
(define watcher
  (spawn (async-lambda ()
           (let (started (spawn-monitor (async-lambda () (exit :done)))
                 ref (second started))
             (println "a ref" (ref? ref))
             (receive (list :down r pid reason)
                      (println "down" (equals r ref) reason))))))

(await (wait-exit watcher))
;out> a ref true
;out> down true :done
;=> :normal
```

## Channel operations

When a process ends for any reason, every `chan-take`, `chan-put`, `alts` or `select` it started on a
[channel](channels.md) is withdrawn. That includes `<!` and `>!`.

A withdrawn operation leaves the channel's queue, so it can't swallow a later value, and the pending counts in
[`chan-info`](channels.md#looking-inside) go down. If a take had already received a value, that value is lost, like a
message sent to the process.

The task from one of these operations is cancelled too, even if another process holds it. Share the channel, not the
task. The [.NET adapters](channels-dotnet.md) use their own cancellation tokens.
