(require lispish.common-lisp :refer (defclass make-instance slot-value))
(defclass s () ((a :initarg :a)))
(slot-value (make-instance 's) 'b)
