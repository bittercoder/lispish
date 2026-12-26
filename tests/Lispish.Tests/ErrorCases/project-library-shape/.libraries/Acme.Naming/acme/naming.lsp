(module acme.naming (export with-name))
(defmacro with-name (name value & body)
  (declare (shape (:name name) value & body))
  `(let (,name ,value) ,@body))
