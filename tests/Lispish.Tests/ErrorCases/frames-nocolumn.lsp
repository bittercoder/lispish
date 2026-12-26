(require lispish.frames :as f)
(def s (f/columns :fruit ["a"] :units [1]))
(f/column s :unit)
