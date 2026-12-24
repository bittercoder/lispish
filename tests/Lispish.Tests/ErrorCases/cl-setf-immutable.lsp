(require lispish.common-lisp :refer (setf elt))
(define xs (list 1 2))
(setf (elt xs 0) 5)
