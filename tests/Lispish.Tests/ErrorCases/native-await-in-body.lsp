(define-async (wait-each)
  (for-range (i 0 3)
    (await (delay-async 1))))
(await (wait-each))
