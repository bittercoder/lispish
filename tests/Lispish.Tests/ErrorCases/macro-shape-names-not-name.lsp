(defmacro fn1 (params & body)
  (declare (shape (:names params) & body))
  `(lambda ,params ,@body))
(fn1 (a 2) a)
