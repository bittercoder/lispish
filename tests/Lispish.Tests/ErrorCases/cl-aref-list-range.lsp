(require lispish.common-lisp :refer (aref make-array))
(define items (make-array 2 :adjustable true))
(aref items 7)
