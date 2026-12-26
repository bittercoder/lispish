(require lispish.frames :as f)
(def t (f/columns :fruit ["apple" "pear"] :units [1 2]))
(macroexpand-1 (list 'f/where 't (reduce (fn [a _] (list '- a)) :units (range 100000))))
