(define (w) 1)
(define sup (spawn supervisor :one-for-one (list (child :a w)) :max-restart 1))
(await (wait-exit sup))
(<! (timeout 200))
