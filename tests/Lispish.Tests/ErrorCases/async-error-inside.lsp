(define-async (g x) (+ x "a"))
(define-async (f) (await (g 1)))
(await (f))
