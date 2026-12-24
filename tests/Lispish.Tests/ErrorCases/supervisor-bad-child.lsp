(define sup (spawn supervisor :one-for-one (list 5)))
(println (await (wait-exit sup)))
(<! (timeout 200))
