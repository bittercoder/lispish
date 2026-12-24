(define (f x)
  (raise-error "no" :blame x :fixes 1))
(f 3)
