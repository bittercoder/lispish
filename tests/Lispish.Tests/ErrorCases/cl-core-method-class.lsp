(require lispish.common-lisp :refer (defclass defmethod))
(defclass shape () ())
(defmethod number? ((x shape)) true)
