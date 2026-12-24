(require lispish.common-lisp :refer (defclass make-instance))
(defclass s () ((a :initarg :a)))
(make-instance 's :b 1)
