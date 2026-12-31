(defn needs-number [(n :type Integer)] n)
(defmacro add-one [x] `(+ (needs-number ~x) 1))
(println (add-one "a"))
