; A loop over local variables: lookups, set! and arithmetic, with no calls of the program's own functions.
(defn run [(n :type Integer)] :returns Integer
  (let [total 0 i 0]
    (while (< i n)
      (let [x (* i 3) y (+ i 1)]
        (set! total (+ total (- x y))))
      (set! i (+ i 1)))
    (expect Integer total)))

(defn main [] :returns Integer (run 100000))
