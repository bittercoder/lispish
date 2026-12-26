(require lispish.frames :as f)
(def t (f/columns :fruit ["apple" "pear"] :units [1 2]))
(defn boom [v] (first 1))
(f/agg t :n (boom :units))
