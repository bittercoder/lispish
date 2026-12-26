(require lispish.frames :as f)
(def t (f/columns :fruit ["apple" "pear"] :units [1 2]))
(println (map (fn [d] (f/select d :unit)) (list t)))
