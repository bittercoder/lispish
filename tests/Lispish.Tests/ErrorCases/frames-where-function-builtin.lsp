(require lispish.frames :as f)
(def t (f/columns :units [1 2]))
(f/where t abs)
