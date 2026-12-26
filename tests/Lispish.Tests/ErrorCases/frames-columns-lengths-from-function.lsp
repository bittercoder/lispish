(require lispish.frames :as f)
(defn make [prices]
  (f/columns :fruit ["apple" "pear"] :price prices))
(make [1])
