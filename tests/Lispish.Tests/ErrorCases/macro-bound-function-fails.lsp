(defmacro apply-to-zero [f]
  `(let [g# ~f]
     (+ 1 (g# 0))))
(apply-to-zero (fn [n] (first n)))
