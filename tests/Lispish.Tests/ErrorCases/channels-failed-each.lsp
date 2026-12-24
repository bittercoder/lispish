(define (save order)
  (first order))
(ch/each save (to-chan (list 5)))
(<! (timeout 50))
