(require lispish.frames :as f)
(def t (f/columns :fruit ["apple" "pear"] :units [1 2]))
(defn two [a b] a)
(f/agg t :n (two :units))
