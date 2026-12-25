(define (f n)
  (check-on-error n false "a number" (+ n 1)))
(f "two")
