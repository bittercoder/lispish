(defn f [&key a b]
  (declare (together a "b"))
  a)
