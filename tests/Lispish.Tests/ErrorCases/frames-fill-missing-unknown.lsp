(require lispish.frames :as f)
(def t (f/columns :fruit ["apple" "pear"] :units [1 2]))
(f/fill-missing t :nope 1)
