(define-async (f) (trap-exit))
(define p (spawn f))
(await (wait-exit p))
(<! (timeout 200))
