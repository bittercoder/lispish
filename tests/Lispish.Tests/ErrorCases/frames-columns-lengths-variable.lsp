(require lispish.frames :as f)
(def prices [0.50M])
(f/columns :fruit ["apple" "pear"] :price prices)
