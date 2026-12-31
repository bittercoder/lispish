(defn f [a &key b]
  (declare (at-most-one a b))
  a)
