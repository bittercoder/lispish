(defn number [(n :type Integer)] :returns Integer n)
(println (sort-by number ["a" "b"]))
