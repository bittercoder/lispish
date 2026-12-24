(define p (spawn (async-lambda () (receive :go 1 (after "5" 2)))))
(await (wait-exit p))
