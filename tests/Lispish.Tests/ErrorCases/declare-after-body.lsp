(defn f [&key a b]
  (println a)
  (declare (together a b)))
