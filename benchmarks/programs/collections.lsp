; The sequence functions of the core library, and maps and vectors, over small records of data.
(defn order [i]
  {:id i :customer (str "c" (mod i 7)) :qty (+ 1 (mod i 5)) :price (+ 10 (mod i 13))})

(defn total [o] (* (get o :qty) (get o :price)))

(defn by-customer [orders]
  (reduce (fn [sums o]
            (assoc sums (get o :customer) (+ (get sums (get o :customer) 0) (total o))))
          {}
          orders))

(defn main []
  (let [orders (apply vector (map order (range 1000)))]
    (list (count (filter (fn [o] (> (total o) 40)) orders))
          (reduce + 0 (map total orders))
          (count (by-customer orders)))))
