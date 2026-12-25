(define-async (f)
  `(total ,(await (go 2))))
(await (f))
