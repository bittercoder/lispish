(require lispish.frames :as f)
(def t (f/columns :units [1 2]))
(f/batch t 2)
