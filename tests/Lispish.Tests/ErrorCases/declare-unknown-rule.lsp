(defn f [&key a b]
  (declare (exacly-one a b))
  a)
