(require lispish.frames :as f)
(def fruit (f/columns :fruit ["apple"]))
(f/write fruit "fruit")
