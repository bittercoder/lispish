(require lispish.frames :as f)
(def t (f/columns :fruit ["apple" "pear" "apple"] :units [3 1 2] :kind ["a" "b" "a"]))
(f/histogram t :units :bins 0)
