(define (f x)
  (raise-error "no" :blame x :fix "(oops"))
(f 3)
