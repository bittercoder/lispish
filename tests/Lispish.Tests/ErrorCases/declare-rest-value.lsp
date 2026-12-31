(defn f [mode & xs]
  (declare (limit xs [:a] :when mode :strict))
  xs)
