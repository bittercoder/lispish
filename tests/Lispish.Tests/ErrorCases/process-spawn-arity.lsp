(define p (spawn (async-lambda (a) a)))
(await (wait-exit p))
(<! (timeout 200))
