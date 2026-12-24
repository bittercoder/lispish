(define p (spawn (async-lambda () (first 5))))
(println (await (wait-exit p)))
(<! (timeout 200))
