(require lispish.frames :as f)
(f/with (f/columns :a #(1 100000000000000000000)) :x (/ :a 0))
