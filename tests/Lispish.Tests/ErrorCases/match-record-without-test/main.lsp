(require "shapes.lsp" :refer (Pair))

(defn left [pair] :returns Any
  (match pair
    (Pair a b) a
    :else 0))

(println (left (Pair 1 2)))
