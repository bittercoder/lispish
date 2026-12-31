(defn f [&key path url]
  (declare (at-most-one path url))
  1)
(f :path 1 :url 2)
