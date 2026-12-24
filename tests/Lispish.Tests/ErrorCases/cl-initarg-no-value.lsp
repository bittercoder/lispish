(require lispish.common-lisp :refer (defclass make-instance))
(defclass s () ((a :initarg :a)))
(make-instance (quote s) :a)
