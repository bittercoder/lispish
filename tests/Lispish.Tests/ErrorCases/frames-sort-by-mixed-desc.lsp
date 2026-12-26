(require lispish.frames :as f)
(def n (f/columns :a ["x" 2]))
(f/sort-by n (desc :a))
