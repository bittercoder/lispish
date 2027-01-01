# Names, groups and inspecting

You can give a process a name, send one message to a group of processes, and look at what's running.

## Names

A *registered name* lets you reach a process without passing its pid around. `(register :name pid)` gives it one. You
can then use `(send :name message)`, or `(call :name request)` for a [server](servers.md).

```lisp
(def logger
  (spawn (fn-async []
           (receive m (println "log:" m)))))

(register :logger logger)
(send :logger :hello)
(await (wait-exit logger))
;out> log: :hello
;=> :normal
```

A name belongs to one process, and a process has at most one. The name is freed when the process ends, so a restarted
process can take it. `send` to a name that nothing has does nothing.

`(whereis :name)` returns the pid or `nil`. `(unregister :name)` frees a name, and `(registered)` lists them.

## Looking at processes

`(processes)` returns the pids of the live processes. `(parent)` returns the pid of the process that started the current
one, or `nil` if it was started outside a process.

`(process-info pid)` returns a task for a dictionary about a process. Its keys are `:pid`, `:status`, `:reason`,
`:name`, `:parent`, `:links`, `:monitoring`, `:monitored-by`, `:trap-exit`, `:mailbox-length` and `:reductions` (the
number of `await`s).

`:status` is `:running` for the process that asks. For others it's `:waiting` in a `receive`, `:exited`, or `:runnable`.
`(process-mailbox pid)` returns a task for the messages still in a mailbox.

```lisp
(def p (spawn (fn-async [] (receive :never nil))))
(send p :hello)
(await (System.Threading.Tasks.Task:Delay 30))
(def info (await (process-info p)))
(list (get info :status) (get info :mailbox-length) (await (process-mailbox p)))
;=> (:waiting 1 (:hello))
```

## Process groups

A *group* is a named set of processes that you can send to all at once. `(group-join name)` adds the current process,
and `(group-join name pid)` adds another. `(group-send name message)` sends to every member and returns how many there
were.

```lisp
(def seen (atom {}))

(defn-async listener [(name :type Keyword)] :returns Any
  (receive message (swap! seen assoc name message)))

(def a (spawn listener :a))
(def b (spawn listener :b))
(group-join :all a)
(group-join :all b)
(println (group-send :all :hello))
(await (wait-exit a))
(await (wait-exit b))
(println (get (deref seen) :a))
(println (get (deref seen) :b))
;out> 2
;out> :hello
;out> :hello
```

`(group-leave name)` or `(group-leave name pid)` removes a member. `(group-members name)` returns the pids, and
`(groups)` returns the names of groups that have members. A process is in a group at most once, and leaves every group
when it ends.
