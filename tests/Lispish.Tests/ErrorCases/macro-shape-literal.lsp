(defmacro for (name in coll & body)
  (declare (shape (:name name) (quote in) coll & body))
  `(map (lambda (,name) ,@body) ,coll))
(for x of (list 1) x)
