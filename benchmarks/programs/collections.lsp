; The sequence functions of the core library, and maps and vectors, over small records of data.
(deftype Order {:id Integer :customer String :qty Integer :price Integer})

(defn order [(i :type Integer)] :returns Order
  {:id i :customer (str "c" (mod i 7)) :qty (+ 1 (mod i 5)) :price (+ 10 (mod i 13))})

(defn total [(o :type Order)] :returns Integer (* (:qty o) (:price o)))

(defn by-customer [(orders :type (Seq Order))]
  (reduce (fn [(sums :type (Map String Integer)) (o :type Order)]
            (assoc sums (:customer o) (+ (if-let [sum (get sums (:customer o))] sum 0) (total o))))
          {}
          orders))

(defn main []
  (let [orders (vec (map order (range 1000)))]
    (list (count (filter (fn [(o :type Order)] (> (total o) 40)) orders))
          (reduce + 0 (map total orders))
          (count (by-customer orders)))))
