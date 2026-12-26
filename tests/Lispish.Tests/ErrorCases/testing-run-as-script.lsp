(require lispish.testing :refer (deftest is))
(defn total [a b] (+ a b))
(deftest "adds" (is (= 3 (total 1 2))))
