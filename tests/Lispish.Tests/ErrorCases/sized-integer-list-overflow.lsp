(defn total [(xs :type (List Int32))]
  (reduce + xs))
(total (list 2000000000 2000000000))
