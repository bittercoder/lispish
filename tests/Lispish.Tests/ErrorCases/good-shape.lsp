(define (area shape)
  (case shape
    :square 1
    (raise-error "Unknown shape" :blame shape :hint "Try :square.")))
(area :blob)
