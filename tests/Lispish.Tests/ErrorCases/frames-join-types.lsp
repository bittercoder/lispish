(require lispish.frames :as f)
(def t (f/columns :fruit ["apple" "pear"] :units [1 2]))
(f/join t (f/columns :units ["1"]) :on :units)
