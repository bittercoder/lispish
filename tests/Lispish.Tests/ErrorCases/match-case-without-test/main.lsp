(require "shapes.lsp" :refer (Shape? sq circle circle?))

(defn side [shape] :returns Any
  (match shape
    (circle r) r
    (sq s) s))

(println (side (sq 2)))
