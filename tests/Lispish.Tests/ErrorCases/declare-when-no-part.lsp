(defmacro m [x] (declare (shape (:body x T :when y) (:forall [T]))) x)
