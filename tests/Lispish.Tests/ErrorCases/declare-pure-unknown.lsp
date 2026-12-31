(defn read-it [path]
  (declare pure)
  (System.IO.File:ReadAllText path))
