(require lispish.frames :as f)
(def plan (f/lazy (f/columns :fruit ["apple" "pear"] :units [1 2])))
(def slow (f/where plan (> :fruit 1)))
(f/collect slow)
