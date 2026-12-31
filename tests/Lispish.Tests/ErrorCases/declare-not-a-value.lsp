(defn f [&key source path]
  (declare (require path :when source file))
  path)
