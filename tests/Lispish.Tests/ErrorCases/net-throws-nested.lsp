(defn parse-all [xs] (map (fn [x] (System.Int32:Parse x)) xs))
(println (parse-all (list "1" "two")))
