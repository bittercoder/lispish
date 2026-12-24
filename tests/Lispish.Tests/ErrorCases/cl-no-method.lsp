(require lispish.common-lisp :refer (defmethod))
(defmethod area ((s string)) 1)
(area 5)
