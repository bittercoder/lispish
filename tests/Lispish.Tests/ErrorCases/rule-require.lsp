(defn fetch [&key source path]
  (declare (require path :when source :file))
  path)
(fetch :source :file)
