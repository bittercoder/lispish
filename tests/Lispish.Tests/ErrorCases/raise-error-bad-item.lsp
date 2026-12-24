(define (f & xs) (raise-error nil :blame xs :expected "a number" :item "first"))
(f 1 2)
