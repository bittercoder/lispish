(defn half [(n :type (where Integer (fn [x] (= 0 (mod x 2))) "an even number"))] (/ n 2))
(half 3)
