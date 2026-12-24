(define sup (spawn supervisor :one-4-one (list)))
(println (await (wait-exit sup)))
(<! (timeout 200))
