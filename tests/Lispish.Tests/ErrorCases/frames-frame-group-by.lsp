(require lispish.frames :as f)
(def t (f/columns :fruit ["apple" "pear"] :units [1 2]))
(f/group-by 5 :units)
