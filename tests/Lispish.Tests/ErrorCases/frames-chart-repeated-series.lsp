(require lispish.frames :as f)
(def t (f/columns :fruit ["apple" "pear" "apple"] :units [3 1 2] :kind ["a" "b" "a"]))
(f/line t :x :fruit :y :units :series :kind)
