(define (f x)
  (let (y x)
    (raise-error "no" :blame y)))
(f 1)
