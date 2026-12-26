(require lispish.frames :as f)
(def t (f/columns :fruit ["apple" "pear" "apple"] :units [3 1 2] :kind ["a" "b" "a"]))
(f/bar (f/group-by t :fruit) :x :fruit :y :units)
