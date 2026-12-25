(define (total a b) (+ a b))
(unless (= 3 (total 1 2)) (throw (new System.Exception "total is wrong")))
