(require lispish.frames :as f)
(f/sink (f/columns :a #(1)) "fruit.csv" :short-rows :fill)
