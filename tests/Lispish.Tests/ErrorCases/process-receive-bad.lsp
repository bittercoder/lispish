(define p (spawn (async-lambda () (receive :a))))
(await (wait-exit p))
(<! (timeout 200))
