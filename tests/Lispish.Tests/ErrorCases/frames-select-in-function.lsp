(require lispish.frames :as f)
(def t (f/columns :fruit ["apple" "pear"] :units [1 2]))
(defn g [d]
  (f/select d :unit))
(g t)
