(defmacro guarded (& forms)
  (declare (shape & body (:clause finally & forms)))
  nil)
(guarded (println 1) (finaly (println 2)) (println 3))
