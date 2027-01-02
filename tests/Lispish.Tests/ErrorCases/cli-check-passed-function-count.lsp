(defn add [(a :type Integer) (b :type Integer)] :returns Integer (+ a b))
(count (map add [1 2]))
