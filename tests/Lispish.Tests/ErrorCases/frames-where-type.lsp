(require lispish.frames :as f)
(def s (f/columns :fruit ["a"] :units [1]))
(f/where s (> :fruit 1))
