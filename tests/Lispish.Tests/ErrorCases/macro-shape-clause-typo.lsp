(defmacro branch (x & clauses)
  (declare (shape x (:clause then value) (:clause else value)))
  nil)
(branch true (then 1) (esle 2))
