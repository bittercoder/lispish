(define-async (f n)
  (check-on-error n false "a number" (+ n (await (go 1)))))
(await (f "two"))
