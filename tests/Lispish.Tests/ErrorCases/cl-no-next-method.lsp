(require lispish.common-lisp :refer (defmethod))
(defmethod area ((s integer)) (call-next-method))
(area 5)
