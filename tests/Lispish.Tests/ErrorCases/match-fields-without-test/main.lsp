(require "shapes.lsp" :refer (rect))

(defn width [shape] :returns Any
  (match shape
    (rect w h) w
    :else 0))

(println (width (rect 1 2)))
