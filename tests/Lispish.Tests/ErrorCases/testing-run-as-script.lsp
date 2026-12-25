(require lispish.testing :refer (deftest is))
(define (total a b) (+ a b))
(deftest "adds" (is (= 3 (total 1 2))))
