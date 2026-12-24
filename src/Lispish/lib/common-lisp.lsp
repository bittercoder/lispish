; An opt-in Common Lisp layer: (require lispish.common-lisp :refer (defun setf ...)).
; Written without Lispish's let and cond, because the module defines Common Lisp's own.
(module lispish.common-lisp
  (export t let let* cond
          defun defparameter defvar setf
          mapcar funcall equal eql 1+ 1- evenp oddp
          remove-if remove-if-not every butlast member union intersection set-difference adjoin
          concatenate null length expt pi log
          make-hash-table gethash values multiple-value-bind
          typecase typep cl-typep type-of intern
          dolist dotimes defstruct loop return
          elt aref make-array vector-push-extend cons car cdr
          defclass make-instance slot-value defmethod describe))

(define t true)

; Dotted pairs. cons onto anything core's cons accepts is core's; onto anything else it makes a pair, which car and cdr read like a list.
(define core-cons cons)
(define (cons head tail) (try (core-cons head tail) (catch System.Exception e (pair head tail))))
(define (car x) (if (pair? x) (pair-first x) (first x)))
(define (cdr x) (if (pair? x) (pair-second x) (rest x)))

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
;   or (accessor object), where defclass gave accessor a setter.
(define (cl-accessor-place? place)
  (and (list? place) (symbol? (first place))
       (not (.StartsWith (str (first place)) "."))
       (not (.Contains (str (first place)) ":"))))
(define (cl-assignment place value)
  (if (and (list? place) (equals (first place) 'gethash))
    `(put! ,(first (rest (rest place))) ,(first (rest place)) ,value)
    (if (and (list? place) (equals (first place) 'slot-value))
      `(cl-set-slot-value! ,@(rest place) ,value)
    (if (and (list? place) (or (equals (first place) 'aref) (equals (first place) 'elt)))
      `(cl-aset! ,(first (rest place)) (list ,@(rest (rest place))) ,value)
      (if (cl-accessor-place? place)
        `(,(intern (str "cl-setf-" (first place))) ,@(rest place) ,value)
        `(set! ,place ,value))))))

(define (cl-assignments args)
  (if (empty? args)
    (list)
    (cons (cl-assignment (first args) (first (rest args))) (cl-assignments (rest (rest args))))))

(defmacro setf (& args)
  (if (odd? (count args))
    (throw (new System.ArgumentException "setf expects pairs of a place and a value"))
    `(do ,@(cl-assignments args))))

; (let ((a 1) (b 2)) body...), where a binding is (name value), (name) or name, and all values are made before any is bound.
(define (cl-check-bindings bindings)
  (doseq (binding bindings)
    (when (and (list? binding) (not (empty? binding)) (not (empty? (rest binding))) (not (empty? (rest (rest binding)))))
      (%syntax-error binding "Bad binding" (str "let: a binding is (name value), not " (pr-str binding))
                     "this is not (name value)" "Write one (name value) for each name."))))
(define (cl-binding-name binding) (if (list? binding) (first binding) binding))
(define (cl-binding-value binding)
  (if (and (list? binding) (not (empty? (rest binding)))) (first (rest binding)) nil))
(define (cl-flat names values) (apply concat (map (lambda (n v) (list n v)) names values)))

(defmacro let* (bindings & body)
  (cl-check-bindings bindings)
  `(let ,(cl-flat (map cl-binding-name bindings) (map cl-binding-value bindings)) ,@body))

(defmacro let (bindings & body)
  (cl-check-bindings bindings)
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
(define (null x) (or (nil? x) (and (list? x) (empty? x))))
(define (length coll) (if (cl-array? coll) (.Length coll) (count coll)))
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
      (if (equals type 'vector)
        (apply vector (apply concat sequences))
        (throw (new System.ArgumentException "concatenate expects the type string, list or vector"))))))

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
(define (make-hash-table &key test size) (mutable-dict))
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
(defmethod cl-types ((x vector)) '(vector array sequence))
(defmethod cl-types ((x list)) (if (empty? x) '(null list sequence) '(list cons sequence)))
(defmethod cl-types ((x lazy-seq)) '(list sequence))
(defmethod cl-types ((x function)) '(function))

(define (type-of x) (first (cl-types x)))

(define (cl-typep x type)
  (if (list? type)
    (cl-compound-type x type)
    (or (equals type 't) (equals type true) (not (empty? (member type (cl-types x)))))))
; (typep x 'type) is a macro so that (satisfies f), which names a function, can be turned into that function where the
; type is written out; any other type, including one that is not written out, goes to the function cl-typep.
(define (cl-has-satisfies? type)
  (and (list? type) (or (equals (first type) 'satisfies) (some cl-has-satisfies? type))))
(define (cl-embed type)
  (if (and (list? type) (equals (first type) 'satisfies))
    `(list 'satisfies ,(first (rest type)))
    (if (list? type) `(list ,@(map cl-embed type)) `(quote ,type))))
(defmacro typep (x type)
  (if (and (list? type) (equals (first type) 'quote) (cl-has-satisfies? (first (rest type))))
    `(cl-typep ,x ,(cl-embed (first (rest type))))
    `(cl-typep ,x ,type)))
(define (cl-bound-ok x lo hi)
  (and (or (equals lo '*) (>= x lo)) (or (equals hi '*) (<= x hi))))
(define (cl-compound-type x type)
  (do
    (define head (first type))
    (cond ((equals head 'or) (not (empty? (filter (lambda (t2) (cl-typep x t2)) (rest type)))))
          ((equals head 'and) (every? (lambda (t2) (cl-typep x t2)) (rest type)))
          ((equals head 'not) (not (cl-typep x (first (rest type)))))
          ((equals head 'member) (not (empty? (filter (lambda (m) (equals x m)) (rest type)))))
          ((equals head 'integer)
           (and (cl-typep x 'integer)
                (cl-bound-ok x (if (empty? (rest type)) '* (first (rest type)))
                             (if (< (count type) 3) '* (first (rest (rest type)))))))
          ((equals head 'satisfies) (apply (first (rest type)) (list x)))
          (t (throw (new System.ArgumentException (str "typep: unsupported type specifier " type)))))))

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
  `(%cl-block (doseq (,x ,coll) ,@body) ,@(if (empty? result) (list nil) result)))

(defmacro dotimes ((i n & result) & body)
  (if (empty? result)
    `(%cl-block (doseq (,i (range ,n)) ,@body) nil)
    (do
      (define count (gensym))
      `(let (,count ,n) (%cl-block (doseq (,i (range ,count)) ,@body) (let (,i ,count) ,@result))))))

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

; loop. (return value) leaves the nearest loop with the value, by throwing, so that it works from any depth of code; a
; loop catches it. (loop form...) repeats the forms until a return. The extended form reads clauses given as keywords or
; bare words: for/as (in, across, on a number from/to/below/above/downfrom/downto/by, or = init then step), with,
; repeat, while, until, do, collect, append, sum, count, return, when/if/unless followed by one clause, initially
; and finally. Each clause runs in order on every pass; a for clause that runs out ends the loop. A loop gives its
; collect, append, sum or count, or nil, unless a return clause or a (return) says otherwise.
(defexception ClReturn :base Lispish.ControlTransfer (Value))

(define (return & value) (throw (new ClReturn "return" (first value))))
(define (cl-run-block thunk) (try (thunk) (catch ClReturn e (.Value e))))
; %cl-block is cl-run-block without a function, so that an await in its body still belongs to the async function around it.
(defmacro %cl-block (& body) `(try (do ,@body) (catch ClReturn e# (.Value e#))))

(define (cl-word x)
  (if (or (symbol? x) (keyword? x)) (.ToLowerInvariant (.TrimStart (str x) ":")) nil))
(define (cl-sequence x)
  (if (string? x) (map identity (.ToCharArray x)) (if (or (list? x) (equals x nil)) x (map identity x))))
(define (cl-forms tokens)
  (if (and (not (empty? tokens)) (list? (first tokens))) (cons (first tokens) (cl-forms (rest tokens))) (list)))
(define (cl-after-forms tokens)
  (if (and (not (empty? tokens)) (list? (first tokens))) (cl-after-forms (rest tokens)) tokens))

; A for clause with a number: the options are read into a dict, as from, to, by and so on.
(define (cl-number-words) '("from" "upfrom" "downfrom" "to" "upto" "below" "downto" "above" "by"))
(define (cl-read-options tokens options)
  (if (and (not (empty? tokens)) (not (empty? (filter (lambda (w) (equals w (cl-word (first tokens)))) (cl-number-words)))))
    (do (put! options (cl-word (first tokens)) (first (rest tokens)))
        (cl-read-options (rest (rest tokens)) options))
    tokens))
(define (cl-for-number var tokens)
  (do
    (define options (mutable-dict))
    (define remaining (cl-read-options tokens options))
    (define down (or (has? options "downfrom") (has? options "downto") (has? options "above")))
    (define start (if (has? options "from") (get options "from")
                    (if (has? options "upfrom") (get options "upfrom")
                      (if (has? options "downfrom") (get options "downfrom") 0))))
    (define end-word (first (filter (lambda (w) (has? options w)) '("to" "upto" "below" "downto" "above"))))
    (define exclusive (or (equals end-word "below") (equals end-word "above")))
    (list (list "for-number" var start (if end-word (get options end-word) nil) (not (nil? end-word))
                (if (has? options "by") (get options "by") 1) down exclusive)
          remaining)))

(define (cl-parse-for var tokens)
  (do
    (define word (cl-word (first tokens)))
    (if (or (equals word "in") (equals word "across"))
      (list (list "for-in" var (first (rest tokens))) (rest (rest tokens)))
      (if (equals word "=")
        (if (equals (cl-word (first (drop 2 tokens))) "then")
          (list (list "for-then" var (first (rest tokens)) (first (drop 3 tokens))) (drop 4 tokens))
          (list (list "for-eq" var (first (rest tokens))) (rest (rest tokens))))
        (cl-for-number var tokens)))))

(define (cl-parse-one tokens)
  (do
    (define word (cl-word (first tokens)))
    (define more (rest tokens))
    (define arg (first more))
    (if (or (equals word "for") (equals word "as")) (cl-parse-for arg (rest more))
    (if (equals word "with")
      (if (equals (cl-word (first (rest more))) "=")
        (list (list "with" arg (first (drop 2 more))) (drop 3 more))
        (list (list "with" arg nil) (rest more)))
    (if (equals word "repeat") (list (list "repeat" arg) (rest more))
    (if (or (equals word "while") (equals word "until")) (list (list word arg) (rest more))
    (if (or (equals word "do") (equals word "doing")) (list (list "do" (cl-forms more)) (cl-after-forms more))
    (if (or (equals word "initially") (equals word "finally"))
      (if (equals (cl-word arg) "return")
        (list (list word (list (list 'return (first (rest more))))) (drop 2 more))
        (list (list word (cl-forms more)) (cl-after-forms more)))
    (if (equals word "return") (list (list "return" arg) (rest more))
    (if (not (empty? (filter (lambda (w) (equals w word)) '("collect" "collecting" "append" "appending" "sum" "summing" "count" "counting"))))
      (list (list (.Substring word 0 (if (.EndsWith word "ing") (- (.Length word) 3) (.Length word))) arg) (rest more))
    (if (not (empty? (filter (lambda (w) (equals w word)) '("when" "if" "unless"))))
      (do (define inner (cl-parse-one (rest more)))
          (list (list (if (equals word "unless") "unless" "when") arg (first inner)) (first (rest inner))))
      (throw (new System.ArgumentException (str "loop: unknown clause " (first tokens)))))))))))))))

(define (cl-parse-clauses tokens)
  (if (empty? tokens)
    (list)
    (do (define parsed (cl-parse-one tokens))
        (cons (first parsed) (cl-parse-clauses (first (rest parsed)))))))

; The kind of result is the first accumulating clause: a list for collect and append, a number for sum and count.
(define (cl-accumulation entries)
  (if (empty? entries)
    nil
    (do (define kind (first (first entries)))
        (if (or (equals kind "collect") (equals kind "append")) "list"
        (if (or (equals kind "sum") (equals kind "count")) "number"
        (if (or (equals kind "when") (equals kind "unless"))
          (or (cl-accumulation (list (first (drop 2 (first entries))))) (cl-accumulation (rest entries)))
          (cl-accumulation (rest entries))))))))

; An entry is made ready: a for clause or repeat gives the variables to bind, as a flat list of names and values, and the
; form that moves it on, which is true while it has another value.
(define (cl-ready-number entry)
  (do
    (define var (first (rest entry)))
    (define start (first (drop 2 entry)))
    (define end (first (drop 3 entry)))
    (define has-end (first (drop 4 entry)))
    (define by (first (drop 5 entry)))
    (define down (first (drop 6 entry)))
    (define exclusive (first (drop 7 entry)))
    (define i (gensym))
    (define e (gensym))
    (define b (gensym))
    (define compare (if down (if exclusive '> '>=) (if exclusive '< '<=)))
    (list "advance" (list var nil i start e end b by)
          `(if ,(if has-end `(,compare ,i ,e) true)
             (do (set! ,var ,i) (set! ,i (,(if down '- '+) ,i ,b)) true)
             false))))

(define (cl-ready entry)
  (do
    (define kind (first entry))
    (define state (gensym))
    (if (equals kind "for-in")
      (list "advance" (list (first (rest entry)) nil state `(cl-sequence ,(first (drop 2 entry))))
            `(if (empty? ,state) false
               (do (set! ,(first (rest entry)) (first ,state)) (set! ,state (rest ,state)) true)))
    (if (equals kind "for-eq")
      (list "advance" (list (first (rest entry)) nil) `(do (set! ,(first (rest entry)) ,(first (drop 2 entry))) true))
    (if (equals kind "for-then")
      (list "advance" (list (first (rest entry)) nil state true)
            `(do (set! ,(first (rest entry)) (if ,state ,(first (drop 2 entry)) ,(first (drop 3 entry))))
                 (set! ,state false) true))
    (if (equals kind "repeat")
      (list "advance" (list state (first (rest entry)))
            `(if (> ,state 0) (do (set! ,state (- ,state 1)) true) false))
    (if (equals kind "for-number")
      (cl-ready-number entry)
      entry)))))))

; What an accumulating clause does to the accumulator.
(define (cl-accumulate entry acc)
  (do
    (define kind (first entry))
    (define e (first (rest entry)))
    (if (equals kind "collect") `(set! ,acc (cons ,e ,acc))
    (if (equals kind "append") `(set! ,acc (concat (reverse ,e) ,acc))
    (if (equals kind "sum") `(set! ,acc (+ ,acc ,e))
    (if (equals kind "count") `(if ,e (set! ,acc (+ ,acc 1)) nil)
      (if (equals kind "do") `(do ,@e) nil)))))))

; The body of one pass, each clause then the rest, ending in a call that goes round again, or in the finish.
(define (cl-pass entries acc again finish)
  (if (empty? entries)
    again
    (do
      (define entry (first entries))
      (define kind (first entry))
      (define next (cl-pass (rest entries) acc again finish))
      (if (equals kind "advance") `(if ,(first (drop 2 entry)) ,next ,finish)
      (if (equals kind "while") `(if ,(first (rest entry)) ,next ,finish)
      (if (equals kind "until") `(if ,(first (rest entry)) ,finish ,next)
      (if (equals kind "return") (first (rest entry))
      (if (or (equals kind "when") (equals kind "unless"))
        (do (define inner (first (drop 2 entry)))
            (define test (if (equals kind "when") (first (rest entry)) `(not ,(first (rest entry)))))
            (if (equals (first inner) "return")
              `(if ,test ,(first (rest inner)) ,next)
              `(do (if ,test ,(cl-accumulate inner acc) nil) ,next)))
        `(do ,(cl-accumulate entry acc) ,next)))))))))

(define (cl-entries kind entries) (filter (lambda (e) (equals (first e) kind)) entries))
(define (cl-all-forms kind entries) (apply concat (map (lambda (e) (first (rest e))) (cl-entries kind entries))))

(define (cl-extended-loop tokens)
  (do
    (define entries (map cl-ready (cl-parse-clauses tokens)))
    (define kinds (cl-accumulation entries))
    (define acc (gensym))
    (define again (gensym))
    (define finish (gensym))
    (define bindings
      (concat (apply concat (map (lambda (e) (if (equals (first e) "advance") (first (rest e)) (list))) entries))
              (apply concat (map (lambda (e) (list (first (rest e)) (first (drop 2 e)))) (cl-entries "with" entries)))
              (list acc (if (equals kinds "number") 0 nil))))
    (define steps (filter (lambda (e) (not (or (equals (first e) "with") (equals (first e) "initially") (equals (first e) "finally")))) entries))
    `(cl-run-block
      (lambda ()
        (let ,bindings
          ,@(cl-all-forms "initially" entries)
          (let (,finish (lambda () ,@(cl-all-forms "finally" entries) ,(if (equals kinds "list") `(reverse ,acc) acc))
                ,again (lambda () ,(cl-pass steps acc `(,again) `(,finish))))
            (,again)))))))

(defmacro loop (& tokens)
  (if (or (empty? tokens) (list? (first tokens)))
    (do (define again (gensym))
        `(cl-run-block (lambda () (let (,again (lambda () ,@tokens (,again))) (,again)))))
    (cl-extended-loop tokens)))

; Arrays. A vector (#(1 2 3)) is immutable, and a list is read by position as well. make-array gives a System.Array of
; any rank, with every element 0 unless :initial-element or :initial-contents (nested lists) say otherwise; with
; :adjustable or :fill-pointer it is a List<object> instead, which vector-push-extend grows. A fill pointer is always the
; whole length, or the number it is given, taken from the front of the contents.
(define (cl-array? x) (and (not (vector? x)) (not (list? x)) (not (string? x)) (.IsArray (.GetType x))))

(define (aref array & indexes)
  (if (or (vector? array) (list? array))
    (nth (first indexes) array)
    (if (cl-array? array)
      (.GetValue array indexes)
      (.Item array (first indexes)))))

(define (elt sequence index)
  (if (string? sequence) (.Chars sequence index) (aref sequence index)))

; The assignment behind (setf (aref array i...) value) and (setf (elt sequence i) value), which gives the value.
(define (cl-aset! array indexes value)
  (if (or (vector? array) (list? array) (string? array))
    (throw (new System.ArgumentException "setf: a list, string or vector is immutable"))
    (do (if (cl-array? array)
          (.SetValue array value indexes)
          (set! (.Item array (first indexes)) value))
        value)))

(define (cl-all-indexes dimensions)
  (if (empty? dimensions)
    (list (list))
    (apply concat
           (map (lambda (i) (map (lambda (more) (cons i more)) (cl-all-indexes (rest dimensions))))
                (range (first dimensions))))))

(define (cl-nested contents indexes)
  (if (empty? indexes) contents (cl-nested (nth (first indexes) contents) (rest indexes))))

(define (cl-adjustable-array count element contents fill-pointer)
  (do
    (define items (new System.Collections.Generic.List<System.Object>))
    (define all (if (nil? contents) (map (lambda (i) element) (range count)) contents))
    (doseq (x (if (integer? fill-pointer) (take fill-pointer all) all)) (.Add items x))
    items))

(define (cl-fixed-array dimensions element contents)
  (do
    (define array (System.Array:CreateInstance (System.Type:GetType "System.Object") dimensions))
    (doseq (index (cl-all-indexes dimensions))
      (.SetValue array (if (nil? contents) element (cl-nested contents index)) index))
    array))

(define (make-array dimensions &key (initial-element 0) initial-contents adjustable fill-pointer)
  (do
    (define sizes (if (or (list? dimensions) (vector? dimensions)) (map identity dimensions) (list dimensions)))
    (if (or adjustable fill-pointer)
      (cl-adjustable-array (first sizes) initial-element initial-contents fill-pointer)
      (cl-fixed-array sizes initial-element initial-contents))))

; Adds the item to the end of an adjustable array, and gives the index it went to.
(define (vector-push-extend item array &optional extension)
  (do (.Add array item) (- (.Count array) 1)))

; Classes. (defclass name (superclass) (slot...) option...) is a .NET class of the language's own defclass, named in
; PascalCase (human-powered-conveyance is HumanPoweredConveyance), with one object property for each slot and those of
; the superclass inherited. A slot is a name or (name :accessor f :reader f :writer f :initarg :k :initform expr :documentation "..."),
; where :accessor gives a function f and its setf. make-instance makes one, giving each slot its :initarg or its :initform.
(define cl-classes (mutable-dict))

(define (cl-pascal name)
  (join (map (lambda (w) (if (equals w "") w (str (.ToUpperInvariant (.Substring w 0 1)) (.Substring w 1))))
             (.Split (str name) "-"))))

(define (cl-option options word)
  (if (or (empty? options) (empty? (rest options)))
    nil
    (if (equals (cl-word (first options)) word) (first (rest options)) (cl-option (rest (rest options)) word))))
(define (cl-has-option options word)
  (if (or (empty? options) (empty? (rest options)))
    false
    (if (equals (cl-word (first options)) word) true (cl-has-option (rest (rest options)) word))))

(define (cl-slot-name slot) (if (list? slot) (first slot) slot))
(define (cl-slot-options slot) (if (list? slot) (rest slot) (list)))

; An option that would do nothing is an error. :type only declares, as in Common Lisp, and is not checked.
(define (cl-check-slot-options slot options seen)
  (if (empty? options)
    nil
    (do
      (define word (cl-word (first options)))
      (define fail (lambda (what) (throw (new System.ArgumentException (str "defclass: slot " (cl-slot-name slot) ": " what)))))
      (if (empty? (filter (lambda (w) (equals w word)) '("accessor" "reader" "writer" "initarg" "initform" "documentation" "type" "allocation")))
        (fail (str "unknown slot option " (first options))) nil)
      (if (empty? (rest options)) (fail (str (first options) " has no value")) nil)
      (if (empty? (filter (lambda (w) (equals w word)) seen)) nil (fail (str (first options) " is given twice")))
      (if (and (equals word "allocation") (not (equals (cl-word (first (rest options))) "instance")))
        (fail (str ":allocation " (first (rest options)) " is not supported, as every slot belongs to an instance")) nil)
      (cl-check-slot-options slot (rest (rest options)) (cons word seen)))))

(define (cl-getter name pascal)
  `(define (,name object#) (,(intern (str "." pascal)) object#)))
(define (cl-setter name pascal)
  `(define (,(intern (str "cl-setf-" name)) object# value#) (set! (,(intern (str "." pascal)) object#) value#) value#))
; A :writer is called as (name value object).
(define (cl-writer name pascal)
  `(define (,name value# object#) (set! (,(intern (str "." pascal)) object#) value#) value#))

(define (cl-slot-functions slot)
  (do
    (define pascal (cl-pascal (cl-slot-name slot)))
    (define options (cl-slot-options slot))
    (define accessor (cl-option options "accessor"))
    (define reader (cl-option options "reader"))
    (define writer (cl-option options "writer"))
    (concat (if (nil? accessor) (list) (list (cl-getter accessor pascal) (cl-setter accessor pascal)))
            (if (nil? reader) (list) (list (cl-getter reader pascal)))
            (if (nil? writer) (list) (list (cl-writer writer pascal))))))

; The slot of the same name that a superclass already has, as it was registered, or nil.
(define (cl-inherited-slot super slot)
  (if (nil? super)
    nil
    (first (filter (lambda (spec) (equals (first spec) (str (cl-slot-name slot))))
                   (apply concat (map (lambda (info) (first (drop 3 info))) (cl-class-chain super)))))))

(define (cl-slot-spec super slot)
  (do
    (define options (cl-slot-options slot))
    (define initarg (cl-option options "initarg"))
    (define inherited (cl-inherited-slot super slot))
    `(list ,(str (cl-slot-name slot)) ,(cl-pascal (cl-slot-name slot))
           ,(if (nil? initarg) (if (nil? inherited) nil (first (drop 2 inherited))) (cl-word initarg))
           ,(if (cl-has-option options "initform") `(lambda () ,(cl-option options "initform")) nil))))

;  :default-initargs forms become thunks, run only for a key that is left out.
(define (cl-default-thunks plist)
  (if (or (empty? plist) (empty? (rest plist)))
    (list)
    (concat (list (first plist) `(lambda () ,(first (rest plist)))) (cl-default-thunks (rest (rest plist))))))

(defmacro defclass (name supers slots & options)
  (do
    (define pascal (cl-pascal name))
    (define super (if (empty? supers) nil (first supers)))
    (doseq (s slots) (cl-check-slot-options s (cl-slot-options s) (list)))
    (define members (map (lambda (s) (list 'property (intern (cl-pascal (cl-slot-name s))) 'object))
                         (filter (lambda (s) (nil? (cl-inherited-slot super s))) slots)))
    (define documentation (first (filter (lambda (o) (and (list? o) (equals (cl-word (first o)) "documentation"))) options)))
    (define defaults (first (filter (lambda (o) (and (list? o) (equals (cl-word (first o)) "default-initargs"))) options)))
    `(do (defclass ,(intern pascal) ,@(if (nil? super) members (cons (list :extends (intern (cl-pascal super))) members)))
         (cl-register-class! ,(str name) ,(if (nil? super) nil (str super)) ,pascal (lambda () (new ,(intern pascal)))
                             (list ,@(map (lambda (s) (cl-slot-spec super s)) slots)) ,(if (nil? documentation) nil (first (rest documentation)))
                             ,(if (nil? defaults) nil `(lambda () (list ,@(cl-default-thunks (rest defaults))))))
         ,@(apply concat (map cl-slot-functions slots))
         (quote ,name))))

; A class is (name superclass-name constructor slots documentation), and a slot (name property initarg initform-function).
(define (cl-register-class! name super pascal constructor slots documentation & defaults)
  (put! cl-classes name (list name super constructor slots documentation pascal (if (empty? defaults) nil (first defaults)))))

(define (cl-class-info name)
  (if (has? cl-classes (str name))
    (get cl-classes (str name))
    (throw (new System.ArgumentException (str "no class named " name)))))
(define (cl-class-super info) (first (rest info)))
(define (cl-class-chain name)
  (do
    (define info (cl-class-info name))
    (if (nil? (cl-class-super info)) (list info) (concat (cl-class-chain (cl-class-super info)) (list info)))))

(define (cl-initarg initargs word)
  (if (or (nil? word) (empty? initargs) (empty? (rest initargs)))
    (list)
    (if (equals (cl-word (first initargs)) word) (list (first (rest initargs))) (cl-initarg (rest (rest initargs)) word))))

(define (cl-set-slot! object slot initargs)
  (do
    (define given (cl-initarg initargs (first (drop 2 slot))))
    (define thunk (first (drop 3 slot)))
    (define set (lambda (v) (.SetValue (.GetProperty (.GetType object) (first (rest slot))) object v)))
    (if (not (empty? given)) (set (first given)) (if (nil? thunk) nil (set (thunk))))))

;  (slot-value object 'slot) reads a slot by name, and (setf (slot-value object 'slot) v) writes it.
(define (cl-slot-property object slot)
  (do
    (define property (.GetProperty (.GetType object) (cl-pascal slot)))
    (if (nil? property) (throw (new System.ArgumentException (str "no slot " slot " in " (pr-str object)))) property)))
(define (slot-value object slot) (.GetValue (cl-slot-property object slot) object))
(define (cl-set-slot-value! object slot value) (do (.SetValue (cl-slot-property object slot) object value) value))

; A keyword that no slot or default takes would be dropped. An initialize-instance method may read any, so where
; there is one they are all passed on.
(define (cl-check-initargs class chain given)
  (unless (has? cl-methods "initialize-instance")
    (cl-check-initarg-words class chain given)))
(define (cl-check-initarg-words class chain given)
  (unless (empty? given)
    (when (empty? (rest given))
      (raise-error (str "make-instance: " (pr-str (first given)) " has no value")
                   :title "Missing value" :label "an initarg here has no value"
                   :hint (str "Write a value after " (pr-str (first given)) ".")))
    (let ((word (cl-word (first given))))
      (unless (or (equals word "allow-other-keys") (some (lambda (info) (cl-takes-initarg? info word)) chain))
        (raise-error (str "make-instance: " class " has no initarg " (pr-str (first given)))
                     :title "Unknown initarg" :label "an initarg here is not one of the class"
                     :hint "Add an :initarg to the slot in defclass, or leave the argument out.")))
    (cl-check-initarg-words class chain (rest (rest given)))))
(define (cl-takes-initarg? info word)
  (or (some (lambda (slot) (equals (first (drop 2 slot)) word)) (first (drop 3 info)))
      (let ((thunk (first (drop 6 info))))
        (and (not (nil? thunk)) (not (empty? (cl-initarg (thunk) word)))))))

; The initargs given, then each :default-initargs key they leave out, the most specific class first.
(define (cl-with-defaults chain initargs)
  (if (empty? chain)
    initargs
    (do
      (define thunk (first (drop 6 (last chain))))
      (define defaults (if (nil? thunk) (list) (thunk)))
      (define (add given rest-of)
        (if (or (empty? rest-of) (empty? (rest rest-of)))
          given
          (add (if (empty? (cl-initarg given (cl-word (first rest-of)))) (concat given (list (first rest-of) ((first (rest rest-of))))) given)
               (rest (rest rest-of)))))
      (cl-with-defaults (take (- (count chain) 1) chain) (add initargs defaults)))))

(define (make-instance class & given)
  (do
    (define chain (cl-class-chain class))
    (cl-check-initargs class chain given)
    (define initargs (cl-with-defaults chain given))
    (define object ((first (drop 2 (last chain)))))
    (doseq (info chain) (doseq (slot (first (drop 3 info))) (cl-set-slot! object slot initargs)))
    (cl-dispatch "initialize-instance" (cons object initargs) false)
    object))

; Methods. (defmethod name [:before|:after] ((object class) other &rest more) body...) adds to a generic function of its own,
; made on the first defmethod, that is chosen by the classes of all its required arguments: a class defined by defclass
; (a subclass counts as its superclass), a type name such as integer or string, or t or no class for any. The most
; specific method runs, preceded by every :before method, most specific first, and followed by every :after method,
; least specific first. An :around method wraps all of those, and call-next-method (with the same arguments, or
; new ones) in an around or primary method goes on to the next one; next-method-p says whether there is one.
(define cl-methods (mutable-dict))

(define (cl-param-name p) (if (list? p) (first p) p))
(define (cl-marker? p) (and (symbol? p) (.StartsWith (str p) "&")))
(define (cl-required parameters)
  (if (or (empty? parameters) (cl-marker? (first parameters))) (list) (cons (first parameters) (cl-required (rest parameters)))))
(define (cl-specialiser p)
  (if (and (list? p) (not (equals (str (first (rest p))) "t"))) (str (first (rest p))) nil))

(defmacro defmethod (name & more)
  (do
    (define qualifier (if (keyword? (first more)) (cl-word (first more)) ""))
    (define rest-of (if (keyword? (first more)) (rest more) more))
    (define parameters (first rest-of))
    (define body (rest rest-of))
    (define own
      `(do (cl-add-method! ,(str name) ,qualifier (list ,@(map cl-specialiser (cl-required parameters)))
                           (lambda (,(intern "call-next-method") ,(intern "next-method-p") ,@(cl-parameters (map cl-param-name parameters))) ,@(cl-body body)))
           (define ,name (cl-generic ,(str name)))))
    ; A name that is already a core generic is extended with a core method, whose parameters are specialised on core types.
    `(do (if (some (lambda (n#) (equals (str (lispish-name-name n#)) ,(str name))) (names :generic))
           ,(cl-core-method name qualifier parameters body)
           ,own)
         (quote ,name))))

; The core type for a Common Lisp type name: most names are the same, a few differ.
(define (cl-core-type name)
  (do
    (define s (str name))
    (if (equals s "integer") 'int (if (equals s "character") 'char (if (equals s "null") 'nil name)))))

(define (cl-core-method name qualifier parameters body)
  (do
    (define problem
      (if (not (equals qualifier ""))
        (str "defmethod: " name " is a core generic function, which has no :" qualifier " methods")
        (if (or (some cl-marker? parameters)
                (some (lambda (p) (and (list? p) (has? cl-classes (str (first (rest p)))))) parameters))
          (str "defmethod: " name " is a core generic function, which takes a fixed number of parameters and only core types, not &rest or a class from defclass")
          nil)))
    (if problem
      `(throw (new System.ArgumentException ,problem))
      `(defmethod ,name ,(map (lambda (p) (if (and (list? p) (not (equals (str (first (rest p))) "t")))
                                             (list (first p) (cl-core-type (first (rest p))))
                                             (cl-param-name p)))
                              parameters)
         ,@(cl-body body)))))

(define (cl-add-method! name qualifier specialisers fn)
  (do
    (define others (filter (lambda (m) (not (and (equals (first m) qualifier) (equals (str (first (rest m))) (str specialisers)))))
                           (get cl-methods name (list))))
    (put! cl-methods name (concat others (list (list qualifier specialisers fn))))))

(define (cl-generic name) (lambda (& args) (cl-dispatch name args true)))

; The class names of a value, most specific first, ending in t.
(define (cl-class-names name)
  (do
    (define info (cl-class-info name))
    (if (nil? (cl-class-super info)) (list name) (cons name (cl-class-names (cl-class-super info))))))
;  A class that is defined again has a new .NET type, whose name ends in _v and a number.
(define (cl-registered-class type-name)
  (do
    (define pascal (System.Text.RegularExpressions.Regex:Replace (str type-name) "_v[0-9]+$" ""))
    (first (filter (lambda (info) (equals (first (drop 5 info)) pascal)) (.Values cl-classes)))))
(define (cl-cpl x)
  (do
    (define names (map str (cl-types x)))
    (define info (cl-registered-class (first names)))
    (concat (if (nil? info) names (cl-class-names (first info))) (list "t"))))

(define (cl-index item items position)
  (if (empty? items) 1000 (if (equals (first items) item) position (cl-index item (rest items) (+ position 1)))))
(define (cl-rank method cpls)
  (map (lambda (cpl i)
         (do (define spec (first (drop i (first (rest method)))))
             (if (nil? spec) 1000 (cl-index spec cpl 0))))
       cpls (range (count cpls))))
(define (cl-applies? method cpls)
  (and (<= (count (first (rest method))) (count cpls))
       (every (lambda (spec cpl) (or (nil? spec) (not (equals (cl-index spec cpl 0) 1000))))
              (first (rest method)) (take (count (first (rest method))) cpls))))
(define (cl-rank-before? a b)
  (if (empty? a) false
    (if (< (first a) (first b)) true
      (if (> (first a) (first b)) false (cl-rank-before? (rest a) (rest b))))))

; A chain of methods as one function of an argument list: each method gets call-next-method, which with no arguments
; passes on those it was given, and next-method-p. After the last method, last-step runs, or it is an error.
(define (cl-chain name fns last-step reaches)
  (lambda (args)
    (if (empty? fns)
      (last-step args)
      (do
        (define next (cl-chain name (rest fns) last-step reaches))
        (apply (first fns)
               (lambda (& new) (next (if (empty? new) args new)))
               (lambda () (or (not (empty? (rest fns))) reaches))
               args)))))

(define (cl-dispatch name args primary-required)
  (do
    (define cpls (map cl-cpl args))
    (define applicable
      (sort (lambda (a b) (cl-rank-before? (cl-rank a cpls) (cl-rank b cpls)))
            (filter (lambda (m) (cl-applies? m cpls)) (get cl-methods name (list)))))
    (define (of qualifier) (map (lambda (m) (first (drop 2 m))) (filter (lambda (m) (equals (first m) qualifier)) applicable)))
    (define primary (of ""))
    (if (and primary-required (empty? primary))
      (throw (new System.ArgumentException (str "no applicable method for " name " with arguments " (join " " (map pr-str args)))))
      nil)
    (define no-next (lambda (a) (throw (new System.ArgumentException (str "call-next-method: no next method for " name)))))
    (define inner
      (lambda (a)
        (do
          (doseq (f (of "before")) (apply f nil nil a))
          (define result (if (empty? primary) nil ((cl-chain name primary no-next false) a)))
          (doseq (f (reverse (of "after"))) (apply f nil nil a))
          result)))
    ((cl-chain name (of "around") inner true) args)))

; (describe 'class) or (describe object) prints what is known of a class defined by defclass, or an instance of one.
(define (describe x)
  (do
    (define by-name (and (or (symbol? x) (string? x)) (has? cl-classes (str x))))
    (define info (if by-name (cl-class-info x) (cl-registered-class (first (map str (cl-types x))))))
    (if (nil? info)
      (println (pr-str x) "is a" (first (cl-types x)))
      (do
        (define chain (cl-class-chain (first info)))
        (println (if by-name (str (first info) " is a class") (str (pr-str x) " is an instance of " (first info)))
                 (str "(.NET " (first (drop 5 info)) ")"))
        (if (nil? (first (drop 4 info))) nil (println (str "  Documentation: " (first (drop 4 info)))))
        (if (nil? (cl-class-super info)) nil (println (str "  Superclasses: " (join " " (rest (cl-class-names (first info)))))))
        (println "  Slots:")
        (doseq (c chain)
          (doseq (slot (first (drop 3 c)))
            (println (str "    " (first slot)
                          (if (nil? (first (drop 2 slot))) "" (str "  :initarg :" (first (drop 2 slot))))
                          (if (nil? (first (drop 3 slot))) "" "  with an :initform")
                          (if by-name "" (str "  = " (pr-str (.GetValue (.GetProperty (.GetType x) (first (rest slot))) x))))))))))
    nil))
