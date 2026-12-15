; An opt-in Common Lisp layer: (require common-lisp :refer (defun setf ...)).
; Written without Lispish's let and cond, because the module defines Common Lisp's own.
(module lispish.common-lisp (export t let let* cond))

(define t true)

; (let ((a 1) (b 2)) body...), where a binding is (name value), (name) or name, and all values are made before any is bound.
(define (cl-binding-name binding) (if (list? binding) (first binding) binding))
(define (cl-binding-value binding)
  (if (and (list? binding) (not (empty? (rest binding)))) (first (rest binding)) nil))
(define (cl-flat names values) (apply concat (map (lambda (n v) (list n v)) names values)))

(defmacro let* (bindings & body)
  `(let ,(cl-flat (map cl-binding-name bindings) (map cl-binding-value bindings)) ,@body))

(defmacro let (bindings & body)
  (if (> (count bindings) 1)
    (let-in-parallel bindings body)
    `(let* ,bindings ,@body)))

(define (let-in-parallel bindings body)
  (do
    (define names (map cl-binding-name bindings))
    (define temps (map (lambda (n) (gensym)) bindings))
    `(let ,(cl-flat temps (map cl-binding-value bindings))
       (let ,(cl-flat names temps) ,@body))))

; (cond (test result...)...), where a clause with no result gives the test, and (t ...) is the else.
(define (cond-clauses clauses)
  (if (empty? clauses)
    nil
    (if (empty? (rest (first clauses)))
      `(or ,(first (first clauses)) ,(cond-clauses (rest clauses)))
      `(if ,(first (first clauses)) (do ,@(rest (first clauses))) ,(cond-clauses (rest clauses))))))

(defmacro cond (& clauses) (cond-clauses clauses))
