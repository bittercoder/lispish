(require lispish.frames :as f)
(def sales (f/columns :fruit ["apple" "pear"] :units [1 2]))
(f/with sales :more (+ :fruit 1))
