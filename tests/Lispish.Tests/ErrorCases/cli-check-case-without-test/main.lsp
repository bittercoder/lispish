(require "shapes.lsp" :refer (sq))

(defn side [shape] :returns Any
  (match shape
    (sq s) s
    :else 0))

(println (side (sq 2)))
