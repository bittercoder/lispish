(require lispish.frames :as f)
(defrecord sale (fruit units))
(f/bar (list (sale "apple" 3)) :x :fruit :y :units)
