; An opt-in Common Lisp layer: (require common-lisp :refer (defun setf ...)).
; Written without Lispish's let and cond, because the module defines Common Lisp's own.
(module lispish.common-lisp
  (export t let let* cond
          defun defparameter defvar setf
          mapcar funcall equal eql 1+ 1- evenp oddp
          remove-if remove-if-not every butlast member union intersection set-difference adjoin
          concatenate null length expt pi log
          make-hash-table gethash values multiple-value-bind
          typecase typep type-of intern
          dolist defstruct))

(define t true)

; Definitions. (defun name (parameter...) body...) is define, with &rest for Lispish's &, and a docstring dropped.
(define (cl-parameters parameters) (map (lambda (p) (if (equals p '&rest) '& p)) parameters))
(define (cl-body body)
  (if (and (string? (first body)) (not (empty? (rest body)))) (rest body) body))

(defmacro defun (name parameters & body)
  `(define (,name ,@(cl-parameters parameters)) ,@(cl-body body)))

(defmacro defparameter (name value) `(define ,name ,value))

; defvar leaves a name that already has a value alone, and a name given no value unbound.
(defmacro defvar (name & value)
  (if (empty? value)
    `(quote ,name)
    `(do (if (try ,name true (catch System.Exception e# false)) nil (define ,name ,(first value)))
         (quote ,name))))

; (setf place value ...), where a place is a name, or a member such as (.Capacity sb), as set! takes, or (gethash key table).
(define (cl-assignment place value)
  (if (and (list? place) (equals (first place) 'gethash))
    `(put! ,(first (rest (rest place))) ,(first (rest place)) ,value)
    `(set! ,place ,value)))

(define (cl-assignments args)
  (if (empty? args)
    (list)
    (cons (cl-assignment (first args) (first (rest args))) (cl-assignments (rest (rest args))))))

(defmacro setf (& args)
  (if (odd? (count args))
    (throw (new System.ArgumentException "setf expects pairs of a place and a value"))
    `(do ,@(cl-assignments args))))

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

; Functions
(define mapcar map)
(define (funcall f & args) (apply f args))
(define equal equals)
(define (eql a b)
  (if (or (list? a) (string? a)) (System.Object:ReferenceEquals a b) (equals a b)))
(define 1+ inc)
(define 1- dec)
(define evenp even?)
(define oddp odd?)
(define (null x) (null? x))
(define (length coll) (count coll))
(define (remove-if-not pred coll) (filter pred coll))
(define (remove-if pred coll) (filter (complement pred) coll))
(define (every pred coll & more)
  (if (empty? more) (every? pred coll) (every? identity (apply map pred coll more))))
(define (butlast coll &optional (n 1)) (take (max 0 (- (count coll) n)) coll))

; Sets, as lists. A :test other than equal says when two items are the same.
(define (member item coll &key (test equal))
  (if (empty? coll)
    nil
    (if (test item (first coll)) coll (member item (rest coll) :test test))))
(define (adjoin item coll &key (test equal))
  (if (member item coll :test test) coll (cons item coll)))
(define (union a b &key (test equal))
  (concat a (remove-if (lambda (x) (member x a :test test)) b)))
(define (intersection a b &key (test equal))
  (filter (lambda (x) (member x b :test test)) a))
(define (set-difference a b &key (test equal))
  (remove-if (lambda (x) (member x b :test test)) a))

(define (concatenate type & sequences)
  (if (equals type 'string)
    (apply str sequences)
    (if (equals type 'list)
      (apply concat sequences)
      (throw (new System.ArgumentException "concatenate expects the type string or list")))))

; Numbers: integers stay exact, as (expt 2 100) does in Common Lisp, and a negative power gives a ratio.
(define (integer-expt base power product)
  (if (= power 0)
    product
    (if (odd? power)
      (integer-expt base (- power 1) (* product base))
      (integer-expt (* base base) (quot power 2) product))))
(define (expt base power)
  (if (and (integer? base) (integer? power))
    (if (< power 0) (/ 1 (integer-expt base (- power) 1)) (integer-expt base power 1))
    (System.Math:Pow base power)))
(define pi System.Math:PI)
(define (log x &optional base)
  (if base (System.Math:Log x base) (System.Math:Log x)))

; Hash tables are dictionaries. gethash gives the value, or the default (nil) when the key is missing.
(define (make-hash-table &key test size) (dict))
(define (gethash key table &optional default)
  (if (has? table key) (get table key) default))

; Multiple values. (values a b) is a tuple, and a tuple of one value is that value. Only multiple-value-bind takes a
; tuple apart, and it reads a plain value as a tuple of one, so a function that returns a value needs no change.
; Elsewhere a tuple is an ordinary value, not its first. A direct (gethash ...) in multiple-value-bind also gives
; whether the key was found.
(defrecord cl-values (items))

(define (values & items)
  (if (and (not (empty? items)) (empty? (rest items))) (first items) (cl-values items)))

(define (cl-value-list x) (if (cl-values? x) (cl-values-items x) (list x)))
(define (cl-gethash-values key table &optional default)
  (values (gethash key table default) (has? table key)))
(define (cl-values-form form)
  (if (and (list? form) (equals (first form) 'gethash)) `(cl-gethash-values ,@(rest form)) form))
(define (cl-nth n coll) (first (drop n coll)))
(define (cl-positions tuple names i)
  (if (empty? names)
    (list)
    (concat (list (first names) `(cl-nth ,i ,tuple)) (cl-positions tuple (rest names) (+ i 1)))))

(defmacro multiple-value-bind (names form & body)
  (do
    (define tuple (gensym))
    `(let (,tuple (cl-value-list ,(cl-values-form form)))
       (let ,(cl-positions tuple names 0)
         ,@body))))

; Types. Each value has a chain of Common Lisp type names, most specific first, which typep, type-of and typecase read.
(defgeneric cl-types (x))
; A .NET object has its class's name. A record is not a .NET object, and shows as #<name :field value ...>.
(define (cl-other-type-name x)
  (try (intern (.Name (.GetType x)))
       (catch System.Exception e
         (intern (first (System.Text.RegularExpressions.Regex:Split (.Substring (pr-str x) 2) "[ >]"))))))
(defmethod cl-types (x) (list (cl-other-type-name x)))
(defmethod cl-types ((x byte)) '(integer rational real number))
(defmethod cl-types ((x int)) '(integer rational real number))
(defmethod cl-types ((x bigint)) '(integer rational real number))
(defmethod cl-types ((x ratio)) '(ratio rational real number))
(defmethod cl-types ((x float)) '(float real number))
(defmethod cl-types ((x double)) '(float real number))
(defmethod cl-types ((x decimal)) '(float real number))
(defmethod cl-types ((x string)) '(string sequence))
(defmethod cl-types ((x char)) '(character))
(defmethod cl-types ((x symbol)) '(symbol))
(defmethod cl-types ((x keyword)) '(keyword symbol))
(defmethod cl-types ((x boolean)) '(boolean symbol))
(defmethod cl-types ((x nil)) '(null list sequence symbol boolean))
(defmethod cl-types ((x list)) (if (empty? x) '(null list sequence) '(list cons sequence)))
(defmethod cl-types ((x lazy-seq)) '(list sequence))
(defmethod cl-types ((x function)) '(function))

(define (type-of x) (first (cl-types x)))

(define (typep x type)
  (if (list? type)
    (cl-compound-type x type)
    (or (equals type 't) (not (empty? (member type (cl-types x)))))))
(define (cl-compound-type x type)
  (if (equals (first type) 'or)
    (not (empty? (filter (lambda (t2) (typep x t2)) (rest type))))
    (if (equals (first type) 'and)
      (every? (lambda (t2) (typep x t2)) (rest type))
      (not (typep x (first (rest type)))))))

; (typecase x (type result...) ... (t result...)), where the first clause whose type x has is the one that is run.
(define (typecase-clauses v clauses)
  (if (empty? clauses)
    nil
    (do
      (define type (first (first clauses)))
      (define body (rest (first clauses)))
      (if (or (equals type 't) (equals type 'otherwise))
        `(do ,@body)
        `(if (typep ,v (quote ,type)) (do ,@body) ,(typecase-clauses v (rest clauses)))))))

(defmacro typecase (x & clauses)
  (do
    (define v (gensym))
    `(let (,v ,x) ,(typecase-clauses v clauses))))

(define (intern name) (new Lispish.Symbol name))

; Iteration. (dolist (x list result) body...) and (dotimes (i n result) body...) give the result form, or nil. dotimes is the language's own, which takes a result form.
(defmacro dolist ((x coll & result) & body)
  `(do (doseq (,x ,coll) ,@body) ,@(if (empty? result) (list nil) result)))

; (defstruct dog name breed age) is a record dog, with make-dog taking its fields as keywords, and dog-p. A field written
; (name default) has that default; any other is nil when left out. A record cannot be changed, so there is no setf of a field.
(define (cl-field-name field) (if (list? field) (first field) field))

(defmacro defstruct (name & fields)
  (do
    (define make (intern (str "make-" name)))
    (define predicate (intern (str name "-p")))
    `(do (defrecord ,name ,(map cl-field-name fields))
         (define (,make &key ,@fields) (,name ,@(map cl-field-name fields)))
         (define (,predicate x#) (,(intern (str name "?")) x#))
         (quote ,name))))
