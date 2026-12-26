(require lispish.frames :as f)
(def df (f/columns :units [1 2]))
(f/from (to-chan (list {:units 1})))
