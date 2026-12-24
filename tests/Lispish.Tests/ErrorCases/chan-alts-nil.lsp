(define-async (f) (await (alts nil)))
(await (f))
