(defn f [(a :type (Atom Integer))]
  (deref a))
(f (atom "ten"))
