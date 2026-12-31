(defn f [&key a b]
  (declare (limit a :x :when b 1))
  a)
