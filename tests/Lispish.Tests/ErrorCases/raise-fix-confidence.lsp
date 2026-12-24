(define (f x)
  (raise-error "no" :blame x :fix "1" :confidence :maybe))
(f 3)
