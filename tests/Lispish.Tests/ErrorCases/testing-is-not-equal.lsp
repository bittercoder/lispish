(require lispish.testing :refer (deftest is))
(define (total a b) (- a b))
(is (= 3 (total 1 2)))
