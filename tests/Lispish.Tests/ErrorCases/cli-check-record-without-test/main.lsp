(require "shapes.lsp" :refer (Box))

(defn content [box] :returns Any
  (match box
    (Box v) v
    :else 0))

(println (content (Box 2)))
