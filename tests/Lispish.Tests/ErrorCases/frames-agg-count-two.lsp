(require lispish.frames :as f)
(def t (f/columns :fruit ["apple" "pear"] :units [1 2]))
(f/agg t :x (count :units :fruit))
