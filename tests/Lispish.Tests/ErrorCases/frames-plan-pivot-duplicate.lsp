(require lispish.frames :as f)
(def t (f/lazy (f/columns :fruit ["apple" "apple"] :day ["mon" "mon"] :units [1 2])))
(def wide (f/pivot-wider t :names-from :day :values-from :units))
(f/collect wide)
