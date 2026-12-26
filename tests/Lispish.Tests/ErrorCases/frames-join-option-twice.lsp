(require lispish.frames :as f)
(def t (f/columns :fruit ["apple" "pear"] :units [1 2]))
(f/join t t :on :units :how :left :how :inner)
