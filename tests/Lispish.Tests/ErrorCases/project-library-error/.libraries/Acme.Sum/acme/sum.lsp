(module acme.sum (export total))
(define (total numbers)
  (+ (count numbers) (first (rest numbers))))
