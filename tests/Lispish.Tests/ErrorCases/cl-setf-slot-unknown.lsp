(require lispish.common-lisp :refer (defclass make-instance setf slot-value))
(defclass s () ((a :initarg :a)))
(setf (slot-value (make-instance 's) 'b) 1)
