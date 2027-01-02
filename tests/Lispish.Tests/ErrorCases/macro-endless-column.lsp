(require lispish.frames :as f)
(defmacro forever [x] `(+ 1 (forever ~x)))
(f/with (f/from [{:a 1}]) :b (forever :a))
