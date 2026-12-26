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
(define (car x)
  (if (pair? x) (pair-first x) (do (check-arg x (%seqable? x) "a list") (first x))))
(define (cdr x)
  (if (pair? x) (pair-second x) (do (check-arg x (%seqable? x) "a list") (rest x))))

; Definitions. (defun name (parameter...) body...) is define, with &rest for Lispish's &, and a docstring dropped.
(define (cl-parameters parameters) (map (lambda (p) (if (equals p '&rest) '& p)) parameters))
(define (cl-body body)
  (if (and (string? (first body)) (not (empty? (rest body)))) (rest body) body))
(define (cl-check-parameters form parameters)
  (unless (list? parameters)
    (%syntax-error parameters "Wrong part" (str form ": the parameters are a list, not " (pr-str parameters))
                   "this is not a list of parameters"
                   (str "Put them in parentheses, as in (" form " name (x y) body...)."))))

(defmacro defun (name parameters & body)
  (cl-check-parameters "defun" parameters)
  `(define (,name ,@(cl-parameters parameters)) ,@(cl-body body)))

(defmacro defparameter (name value) `(define ,name ,value))

; defvar leaves a name that already has a value alone, and a name given no value unbound.
(defmacro defvar (name & value)
  (unless (symbol? name)
    (%syntax-error name "Wrong part" (str "defvar: " (pr-str name) " is not a name") "this is not a name"
                   "Give the variable's name first, as in (defvar total 0)."))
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
(define (cl-immutable-place? place)
  (and (cl-accessor-place? place)
       (some (lambda (name) (equals (first place) name)) '(car cdr first rest nth))))
; An accessor's setter is only there once defclass has run, so it is looked for as the code runs.
(define (cl-accessor-assignment place value)
  (do
    (define setter (intern (str "cl-setf-" (first place))))
    `(if (try ,setter true (catch System.Exception e# false))
       (,setter ,@(rest place) ,value)
       (%syntax-error (quote ,place) "Not a place"
                      ,(str "setf: " (first place) " is not an accessor that can be set")
                      "setf cannot set this"
                      "setf sets a name, (gethash key table), (aref array i), (elt sequence i), (slot-value object 'slot), (.Member object), or an accessor that defclass gave with :accessor."))))
(define (cl-assignment place value)
  (if (not (or (symbol? place) (list? place)))
    (%syntax-error place "Not a place" (str "setf: " (pr-str place) " is not a place that can be set")
                   "this is not a name or a place" "Give a name first, as in (setf total 1).")
  (if (and (list? place) (equals (first place) 'gethash))
    `(put! ,(first (rest (rest place))) ,(first (rest place)) ,value)
    (if (and (list? place) (equals (first place) 'slot-value))
      `(cl-set-slot-value! ,@(rest place) ,value)
    (if (and (list? place) (or (equals (first place) 'aref) (equals (first place) 'elt)))
      `(cl-aset! ,(first (rest place)) (list ,@(rest (rest place))) ,value)
    (if (cl-immutable-place? place)
      (%syntax-error place "Cannot be changed" (str "setf: a list cannot be changed through " (first place))
                     "a list is immutable"
                     "Make a new list and give it the name, as in (setf xs (cons 5 (cdr xs))).")
      (if (cl-accessor-place? place)
        (cl-accessor-assignment place value)
        `(set! ,place ,value))))))))

(define (cl-assignments args)
  (if (empty? args)
    (list)
    (cons (cl-assignment (first args) (first (rest args))) (cl-assignments (rest (rest args))))))

(defmacro setf (& args)
  (when (odd? (count args))
    (%syntax-error (last args) "Missing value" (str "setf: " (pr-str (last args)) " has no value after it")
                   "this has no value after it" "setf takes pairs of a place and a value, as in (setf total 1)."))
  `(do ,@(cl-assignments args)))

; (let ((a 1) (b 2)) body...), where a binding is (name value), (name) or name, and all values are made before any is bound.
(define (cl-bad-binding part message label)
  (%syntax-error part "Bad binding" message label
                 "Write each binding as (name value) inside one list, as in (let ((x 1)) x)."))
(define (cl-check-bindings bindings)
  (unless (list? bindings)
    (cl-bad-binding bindings (str "let: the bindings are a list, not " (pr-str bindings))
                    "this is not a list of bindings"))
  (doseq (binding bindings)
    (when (and (list? binding) (not (empty? binding)) (not (empty? (rest binding))) (not (empty? (rest (rest binding)))))
      (cl-bad-binding binding (str "let: a binding is (name value), not " (pr-str binding)) "this is not (name value)"))
    (define name (cl-binding-name binding))
    (unless (symbol? name)
      (cl-bad-binding (if (nil? name) bindings name) (str "let: " (pr-str name) " is not a name to bind")
                      "this is not a name"))))
(define (cl-binding-name binding) (if (list? binding) (first binding) binding))
(define (cl-binding-value binding)
  (if (and (list? binding) (not (empty? (rest binding)))) (first (rest binding)) nil))
(define (cl-flat names values) (apply concat (map (lambda (n v) (list n v)) names values)))

(defmacro let* (bindings & body)
  (cl-check-bindings bindings)
  `(lisp/let ,(cl-flat (map cl-binding-name bindings) (map cl-binding-value bindings)) ,@body))

(defmacro let (bindings & body)
  (cl-check-bindings bindings)
  (if (> (count bindings) 1)
    (let-in-parallel bindings body)
    `(let* ,bindings ,@body)))

(define (let-in-parallel bindings body)
  (do
    (define names (map cl-binding-name bindings))
    (define temps (map (lambda (n) (gensym)) bindings))
    `(lisp/let ,(cl-flat temps (map cl-binding-value bindings))
       (lisp/let ,(cl-flat names temps) ,@body))))

; (cond (test result...)...), where a clause with no result gives the test, and (t ...) is the else.
(define (cond-clauses clauses)
  (if (empty? clauses)
    nil
    (if (empty? (rest (first clauses)))
      `(or ,(first (first clauses)) ,(cond-clauses (rest clauses)))
      `(if ,(first (first clauses)) (do ,@(rest (first clauses))) ,(cond-clauses (rest clauses))))))

(define (cl-check-clause form part clause shape)
  (unless (and (list? clause) (not (empty? clause)))
    (%syntax-error part "Bad clause" (str form ": a clause is " shape ", not " (pr-str clause))
                   "this is not a clause" (str "Write each clause as " shape "."))))

(defmacro cond (& clauses)
  (doseq (clause clauses) (cl-check-clause "cond" clause clause "(test result...)"))
  (cond-clauses clauses))

; Functions
(define (mapcar f coll & more)
  (check-on-error coll (%seqable? coll) "a sequence"
    (check-on-error f (%function? f) "a function"
      (if (empty? more) (map f coll) (apply map f coll more)))))
; A function is applied in tail position, so that code which recurses through funcall does not nest.
(define (funcall f & args)
  (if (%function? f)
    (apply f args)
    (check-on-error f false "a function" (apply f args))))
(define equal equals)
(define (eql a b)
  (if (or (list? a) (string? a)) (System.Object:ReferenceEquals a b) (equals a b)))
(define (1+ n) (check-on-error n (number? n) "a number" (inc n)))
(define (1- n) (check-on-error n (number? n) "a number" (dec n)))
(define (evenp n) (check-on-error n (number? n) "a number" (even? n)))
(define (oddp n) (check-on-error n (number? n) "a number" (odd? n)))
(define (null x) (or (nil? x) (and (list? x) (empty? x))))
(define (length coll)
  (check-on-error coll (%seqable? coll) "a sequence" (if (cl-array? coll) (.Length coll) (count coll))))
(define (remove-if-not pred coll)
  (check-on-error coll (%seqable? coll) "a sequence"
    (check-on-error pred (%function? pred) "a function" (filter pred coll))))
(define (remove-if pred coll)
  (check-on-error coll (%seqable? coll) "a sequence"
    (check-on-error pred (%function? pred) "a function" (filter (complement pred) coll))))
(define (every pred coll & more)
  (check-on-error coll (%seqable? coll) "a sequence"
    (check-on-error pred (%function? pred) "a function"
      (if (empty? more) (every? pred coll) (every? identity (apply map pred coll more))))))
(define (butlast coll &optional (n 1))
  (check-on-error coll (%seqable? coll) "a sequence" (take (max 0 (- (count coll) n)) coll)))

; Sets, as lists. A :test other than equal says when two items are the same.
(define (member item coll &key (test equal))
  (check-arg coll (%seqable? coll) "a list")
  (if (empty? coll)
    nil
    (if (test item (first coll)) coll (member item (rest coll) :test test))))
(define (adjoin item coll &key (test equal))
  (check-arg coll (%seqable? coll) "a list")
  (if (member item coll :test test) coll (cons item coll)))
(define (union a b &key (test equal))
  (check-arg a (%seqable? a) "a list")
  (check-arg b (%seqable? b) "a list")
  (concat a (remove-if (lambda (x) (member x a :test test)) b)))
(define (intersection a b &key (test equal))
  (check-arg a (%seqable? a) "a list")
  (check-arg b (%seqable? b) "a list")
  (filter (lambda (x) (member x b :test test)) a))
(define (set-difference a b &key (test equal))
  (check-arg a (%seqable? a) "a list")
  (check-arg b (%seqable? b) "a list")
  (remove-if (lambda (x) (member x b :test test)) a))

(define (concatenate type & sequences)
  (if (equals type 'string)
    (apply str sequences)
    (do
      (when (or (equals type list) (equals type vector))
        (raise-error (str "concatenate: the type is given by its name, so quote it, as in '" (if (equals type list) "list" "vector"))
                     :title "Unknown type" :blame type :label "this is the function, not the type's name"
                     :fix (if (equals type list) "'list" "'vector") :confidence :certain
                     :hint (str "Write (concatenate '" (if (equals type list) "list" "vector") " ...).")))
      (unless (or (equals type 'list) (equals type 'vector))
        (%unknown-word type "Unknown type" "concatenate expects the type string, list or vector"
                       (str "concatenate cannot make " (pr-str type)) (list "string" "list" "vector")
                       "types it makes"))
      (%check-each sequences s (%seqable? s) "a sequence")
      (if (equals type 'list)
        (apply concat sequences)
        (apply vector (apply concat sequences))))))

; Numbers: integers stay exact, as (expt 2 100) does in Common Lisp, and a negative power gives a ratio.
(define (integer-expt base power product)
  (if (= power 0)
    product
    (if (odd? power)
      (integer-expt base (- power 1) (* product base))
      (integer-expt (* base base) (quot power 2) product))))
(define (expt base power)
  (check-arg base (number? base) "a number")
  (check-arg power (number? power) "a number")
  (if (and (integer? base) (integer? power))
    (if (< power 0) (/ 1 (integer-expt base (- power) 1)) (integer-expt base power 1))
    (System.Math:Pow base power)))
(define pi System.Math:PI)
(define (log x &optional base)
  (check-arg x (number? x) "a number")
  (check-arg base (or (nil? base) (number? base)) "a number")
  (if base (System.Math:Log x base) (System.Math:Log x)))

; Hash tables are dictionaries. gethash gives the value, or the default (nil) when the key is missing.
(define (make-hash-table &key test size) (mutable-dict))
(define (gethash key table &optional default)
  (check-on-error table false "a hash table, as make-hash-table makes"
    (if (has? table key) (get table key) default)))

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
  (unless (and (list? names) (every? symbol? names))
    (%syntax-error names "Wrong part" (str "multiple-value-bind: the names are a list, not " (pr-str names))
                   "this is not a list of names" "Write it as (multiple-value-bind (a b) (values 1 2) body...)."))
  (do
    (define tuple (gensym))
    `(lisp/let (,tuple (cl-value-list ,(cl-values-form form)))
       (lisp/let ,(cl-positions tuple names 0)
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

; The names that cl-types gives, apart from those of records and .NET types.
(define cl-type-names
  '(t integer rational real number ratio float string sequence character symbol keyword boolean null list cons vector
    array function))

(define (cl-typep x type)
  (if (list? type)
    (cl-compound-type x type)
    (if (or (equals type 't) (equals type true) (not (empty? (member type (cl-types x)))))
      true
      ; A name that no type has is a mistake, and not merely a type that x is not.
      (if (and (symbol? type) (not (member type cl-type-names)) (not (%type-named? type)))
        (%unknown-word type "Unknown type" (str "typep: there is no type " (pr-str type))
                       (str "typep knows no " (pr-str type) " type") (map str cl-type-names) "types")
        false))))
; (typep x 'type) is a macro so that (satisfies f), which names a function, can be turned into that function where the
; type is written out; any other type, including one that is not written out, goes to the function cl-typep.
; What typep and typecase call, whose name a trace leaves out.
(define (%cl-typep x type) (if (cl-typep x type) true false))
(define (cl-has-satisfies? type)
  (and (list? type) (or (equals (first type) 'satisfies) (some cl-has-satisfies? type))))
(define (cl-embed type)
  (if (and (list? type) (equals (first type) 'satisfies))
    `(list 'satisfies ,(first (rest type)))
    (if (list? type) `(list ,@(map cl-embed type)) `(quote ,type))))
(defmacro typep (x type)
  (if (and (list? type) (equals (first type) 'quote) (cl-has-satisfies? (first (rest type))))
    `(%cl-typep ,x ,(cl-embed (first (rest type))))
    `(%cl-typep ,x ,type)))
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
          (t (%unknown-word head "Unknown type specifier" (str "typep: unsupported type specifier " (pr-str type))
                            (str "typep has no " (pr-str head) " type")
                            (list "or" "and" "not" "member" "integer" "satisfies") "compound types")))))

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
  (doseq (clause clauses) (cl-check-clause "typecase" clause clause "(type result...)"))
  (do
    (define v (gensym))
    `(lisp/let (,v ,x) ,(typecase-clauses v clauses))))

(define (intern name) (new Lispish.Symbol name))

; Iteration. (dolist (x list result) body...) and (dotimes (i n result) body...) give the result form, or nil. dotimes is the language's own, which takes a result form.
(defmacro dolist ((x coll & result) & body)
  `(%cl-block (doseq (,x (%walkable ,coll "dolist")) ,@body) ,@(if (empty? result) (list nil) result)))

(defmacro dotimes ((i n & result) & body)
  (if (empty? result)
    `(%cl-block (doseq (,i (range (%count-of ,n "dotimes"))) ,@body) nil)
    (do
      (define count (gensym))
      `(lisp/let (,count (%count-of ,n "dotimes")) (%cl-block (doseq (,i (range ,count)) ,@body) (lisp/let (,i ,count) ,@result))))))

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

(define (return & value)
  (raise-error "return: there is no loop, dolist or dotimes around it to leave"
               :title "Nothing to return from" :label "no loop is around this"
               :hint "return leaves a loop, dolist or dotimes. A function gives the value of its last form."
               :exception (new ClReturn "return" (first value))))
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

; Every clause takes something after its keyword.
(define (cl-need tokens keyword what)
  (when (empty? tokens)
    (%syntax-error keyword "Incomplete loop clause" (str "loop: " (pr-str keyword) " needs " what " after it")
                   "this needs more after it" (str "Write " what " after " (pr-str keyword) "."))))
(define (cl-for-words) '("in" "across" "=" "from" "upfrom" "downfrom" "to" "upto" "below" "downto" "above" "by"))
(define (cl-check-number-options tokens)
  (when (and (not (empty? tokens)) (some (lambda (w) (equals w (cl-word (first tokens)))) (cl-number-words)))
    (cl-need (rest tokens) (first tokens) "a number")
    (cl-check-number-options (rest (rest tokens)))))
(define (cl-check-for keyword var tokens)
  (cl-need tokens var "in, across, from or =")
  (define word (cl-word (first tokens)))
  (unless (some (lambda (w) (equals w word)) (cl-for-words))
    (%unknown-word (first tokens) "Unknown loop clause" (str "loop: " keyword " cannot take " (first tokens))
                   (str "loop's " keyword " has no " (first tokens) " word") (cl-for-words) (str "words after " keyword " and a name")))
  (cl-need (rest tokens) (first tokens) "a value")
  (cl-check-number-options tokens))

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
    (define is (lambda (words) (some (lambda (w) (equals w word)) words)))
    (when (is '("for" "as" "with" "repeat" "while" "until" "return" "initially" "finally" "do" "doing"
                "collect" "collecting" "append" "appending" "sum" "summing" "count" "counting"))
      (cl-need more (first tokens) (if (is '("for" "as" "with")) "a name" "something")))
    (when (is '("when" "if" "unless"))
      (cl-need more (first tokens) "a test and a clause")
      (cl-need (rest more) (first tokens) "a test and a clause"))
    (when (and (is '("do" "doing")) (empty? (cl-forms more)))
      (%syntax-error arg "Bad clause" (str "loop: do takes forms in parentheses, not " (pr-str arg))
                     "this is not a form" "Write it in parentheses, as in do (println x)."))
    (if (or (equals word "for") (equals word "as")) (do (cl-check-for (first tokens) arg (rest more)) (cl-parse-for arg (rest more)))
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
      (%unknown-word (first tokens) "Unknown loop clause" (str "loop: unknown clause " (first tokens))
                     (str "loop has no " (first tokens) " clause")
                     (list "for" "as" "with" "repeat" "while" "until" "do" "collect" "append" "sum" "count" "return"
                           "when" "if" "unless" "initially" "finally")
                     "clauses"))))))))))))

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
        (lisp/let ,bindings
          ,@(cl-all-forms "initially" entries)
          (lisp/let (,finish (lambda () ,@(cl-all-forms "finally" entries) ,(if (equals kinds "list") `(reverse ,acc) acc))
                     ,again (lambda () ,(cl-pass steps acc `(,again) `(,finish))))
            (,again)))))))

(defmacro loop (& tokens)
  (if (or (empty? tokens) (list? (first tokens)))
    (do (define again (gensym))
        `(cl-run-block (lambda () (lisp/let (,again (lambda () ,@tokens (,again))) (,again)))))
    (cl-extended-loop tokens)))

; Arrays. A vector (#(1 2 3)) is immutable, and a list is read by position as well. make-array gives a System.Array of
; any rank, with every element 0 unless :initial-element or :initial-contents (nested lists) say otherwise; with
; :adjustable or :fill-pointer it is a List<object> instead, which vector-push-extend grows. A fill pointer is always the
; whole length, or the number it is given, taken from the front of the contents.
(define (cl-array? x) (and (not (vector? x)) (not (list? x)) (not (string? x)) (.IsArray (.GetType x))))

(define (aref array & indexes)
  (if (or (vector? array) (list? array))
    (do
      (define found (cl-from array (first indexes)))
      (if (empty? found)
        (raise-error (cl-outside "aref" array (first indexes))
                     :title "Index out of range" :blame indexes :item 0 :label "there is no such item"
                     :hint (cl-last-index array) :exception (new System.ArgumentOutOfRangeException "index"))
        (first found)))
    (do
      (check-arg array (not (or (nil? array) (number? array) (string? array))) "an array, list or vector")
      (try
        (if (cl-array? array)
          (.GetValue array indexes)
          (.Item array (first indexes)))
        (catch System.IndexOutOfRangeException e
          (raise-error (str "aref: index " (join " " (map str indexes)) " is outside the array")
                       :title "Index out of range" :blame indexes :item 0 :label "the array has no such element"
                       :hint "Indexes count from 0." :exception e))
        (catch System.ArgumentOutOfRangeException e
          (raise-error (str "aref: index " (join " " (map str indexes)) " is outside the array")
                       :title "Index out of range" :blame indexes :item 0 :label "the array has no such element"
                       :hint "Indexes count from 0." :exception e))))))

; The item of a list or vector at an index it has, for elt and aref.
(define (cl-from sequence index)
  (if (and (integer? index) (>= index 0)) (drop index sequence) (list)))
(define (cl-outside who sequence index)
  (str who ": index " index " is outside the " (if (vector? sequence) "vector" "list")))
(define (cl-last-index sequence)
  (if (empty? sequence)
    "It is empty, so it has no item at any index."
    (str "Indexes count from 0, so the last here is " (- (count sequence) 1) ".")))

(define (elt sequence index)
  (if (or (vector? sequence) (list? sequence))
    (do
      (define found (cl-from sequence index))
      (if (empty? found)
        (raise-error (cl-outside "elt" sequence index)
                     :title "Index out of range" :blame index :label "there is no such item"
                     :hint (cl-last-index sequence) :exception (new System.ArgumentOutOfRangeException "index"))
        (first found)))
    (if (string? sequence)
      (try (.Chars sequence index)
        (catch System.IndexOutOfRangeException e
          (raise-error (str "elt: index " index " is outside the string")
                       :title "Index out of range" :blame index :label "the string has no such character"
                       :hint "Indexes count from 0." :exception e)))
      (aref sequence index))))

; The assignment behind (setf (aref array i...) value) and (setf (elt sequence i) value), which gives the value.
(define (cl-aset! array indexes value)
  (if (or (vector? array) (list? array) (string? array))
    (raise-error "setf: a list, string or vector is immutable"
                 :title "Cannot be changed" :blame array :label "this cannot be changed"
                 :hint "make-array gives an array that can be changed, as in (make-array 3)."
                 :exception (new System.ArgumentException "setf: a list, string or vector is immutable"))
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
    (check-arg dimensions
               (if (or (list? dimensions) (vector? dimensions)) (every? integer? dimensions) (integer? dimensions))
               "a size, or a list of sizes")
    (define sizes (if (or (list? dimensions) (vector? dimensions)) (map identity dimensions) (list dimensions)))
    (if (or adjustable fill-pointer)
      (cl-adjustable-array (first sizes) initial-element initial-contents fill-pointer)
      (cl-fixed-array sizes initial-element initial-contents))))

; Adds the item to the end of an adjustable array, and gives the index it went to.
(define (vector-push-extend item array &optional extension)
  (do
    (when (or (nil? array) (cl-array? array))
      (raise-error "vector-push-extend: the array has a fixed length"
                   :title "Fixed length" :label "this array cannot grow"
                   :hint "Make it with (make-array 0 :adjustable t), or give it a :fill-pointer.")) (.Add array item) (- (.Count array) 1)))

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
(define (cl-slot-options-known)
  '(":accessor" ":reader" ":writer" ":initarg" ":initform" ":documentation" ":type" ":allocation"))
(define (cl-check-slot-options slot options seen)
  (if (empty? options)
    nil
    (do
      (define option (first options))
      (define word (cl-word option))
      (define who (str "defclass: slot " (cl-slot-name slot) ": "))
      (unless (some (lambda (known) (equals known (str ":" word))) (cl-slot-options-known))
        (%unknown-word option "Unknown slot option" (str who "unknown slot option " (pr-str option))
                       (str "a slot has no " (pr-str option) " option") (cl-slot-options-known) "slot options"))
      (when (empty? (rest options))
        (%syntax-error option "Missing value" (str who (pr-str option) " has no value") "this has no value after it"
                       (str "Write a value after " (pr-str option) ".")))
      (when (some (lambda (w) (equals w word)) seen)
        (%syntax-error option "Option given twice" (str who (pr-str option) " is given twice") "given a second time here"
                       (str "Keep one " (pr-str option) ". For a second function, use :reader or :writer.")))
      (when (and (equals word "allocation") (not (equals (cl-word (first (rest options))) "instance")))
        (%syntax-error option "Not supported"
                       (str who ":allocation " (pr-str (first (rest options))) " is not supported, as every slot belongs to an instance")
                       "every slot belongs to an instance" "Leave :allocation out, or keep the value in a defvar."))
      (cl-check-slot-options slot (rest (rest options)) (cons word seen)))))

(define (cl-check-class-option option)
  (unless (and (list? option)
               (some (lambda (w) (equals w (cl-word (first option)))) '("documentation" "default-initargs")))
    (%syntax-error option "Unknown class option" (str "defclass: unknown class option " (pr-str option))
                   "defclass has no such option" "Its options are (:documentation text) and (:default-initargs key value...).")))

(define (cl-class-names-defined) (map identity (.Keys cl-classes)))
(define (%cl-check-class name who)
  (unless (has? cl-classes (str name))
    (if (empty? (cl-class-names-defined))
      (%syntax-error name "Unknown class" (str who ": no class named " name) (str "there is no class " name)
                     (str "Define it first, with (defclass " name " () (slot...))."))
      (%unknown-word name "Unknown class" (str who ": no class named " name) (str "there is no class " name)
                     (cl-class-names-defined) "classes"))))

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
  (if (or (nil? super) (not (has? cl-classes (str super))))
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
    (doseq (option options) (cl-check-class-option option))
    (define members (map (lambda (s) (list 'property (intern (cl-pascal (cl-slot-name s))) 'object))
                         (filter (lambda (s) (nil? (cl-inherited-slot super s))) slots)))
    (define documentation (first (filter (lambda (o) (and (list? o) (equals (cl-word (first o)) "documentation"))) options)))
    (define defaults (first (filter (lambda (o) (and (list? o) (equals (cl-word (first o)) "default-initargs"))) options)))
    `(do ,@(if (nil? super) (list) (list `(%cl-check-class (quote ,super) "defclass")))
         (lisp/defclass ,(intern pascal) ,@(if (nil? super) members (cons (list :extends (intern (cl-pascal super))) members)))
         (cl-register-class! ,(str name) ,(if (nil? super) nil (str super)) ,pascal (lambda () (new ,(intern pascal)))
                             (list ,@(map (lambda (s) (cl-slot-spec super s)) slots)) ,(if (nil? documentation) nil (first (rest documentation)))
                             ,(if (nil? defaults) nil `(lambda () (list ,@(cl-default-thunks (rest defaults))))))
         ,@(apply concat (map cl-slot-functions slots))
         (quote ,name))))

; A class is (name superclass-name constructor slots documentation), and a slot (name property initarg initform-function).
(define (cl-register-class! name super pascal constructor slots documentation & defaults)
  (put! cl-classes name (list name super constructor slots documentation pascal (if (empty? defaults) nil (first defaults)))))

(define (cl-class-info name) (get cl-classes (str name)))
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
  (if (nil? object) nil (.GetProperty (.GetType object) (cl-pascal slot))))
(define (cl-slot-hint object)
  (do
    (define info (cl-registered-class (first (map str (cl-types object)))))
    (if (nil? info)
      "slot-value reads an instance of a class that defclass made."
      (str "Its slots are: "
           (join ", " (apply concat (map (lambda (c) (map (lambda (s) (first s)) (first (drop 3 c))))
                                         (cl-class-chain (first info)))))
           "."))))
(define (slot-value object slot)
  (define property (cl-slot-property object slot))
  (when (nil? property)
    (raise-error (str "slot-value: no slot " slot " in " (pr-str object))
                 :blame slot :title "Unknown slot" :label "there is no such slot" :hint (cl-slot-hint object)))
  (.GetValue property object))
(define (cl-set-slot-value! object slot value)
  (define property (cl-slot-property object slot))
  (when (nil? property)
    (raise-error (str "setf: no slot " slot " in " (pr-str object))
                 :blame slot :title "Unknown slot" :label "there is no such slot" :hint (cl-slot-hint object)))
  (.SetValue property object value)
  value)

; A keyword that no slot or default takes would be dropped. An initialize-instance method may read any, so where
; there is one they are all passed on.
; What is wrong with the initargs from the one at the index on, as (index title message label hint), or nil.
(define (cl-initarg-problem class chain given index)
  (if (empty? given)
    nil
    (if (empty? (rest given))
      (list index "Missing value" (str "make-instance: " (pr-str (first given)) " has no value")
            "this has no value after it" (str "Write a value after " (pr-str (first given)) "."))
      (do
        (define word (cl-word (first given)))
        (if (or (equals word "allow-other-keys") (some (lambda (info) (cl-takes-initarg? info word)) chain))
          (cl-initarg-problem class chain (rest (rest given)) (+ index 2))
          (list index "Unknown initarg" (str "make-instance: " class " has no initarg " (pr-str (first given)))
                (str class " does not take this") (cl-initarg-hint chain)))))))
(define (cl-initarg-hint chain)
  (do
    (define words (filter (lambda (w) (not (nil? w)))
                          (apply concat (map (lambda (info) (map (lambda (s) (first (drop 2 s))) (first (drop 3 info)))) chain))))
    (if (empty? words)
      "Add an :initarg to the slot in defclass, or leave the argument out."
      (str "Its initargs are " (join ", " (map (lambda (w) (str ":" w)) words))
           ". Add an :initarg to a slot in defclass for another."))))
(define (cl-takes-initarg? info word)
  (or (some (lambda (slot) (equals (first (drop 2 slot)) word)) (first (drop 3 info)))
      (lisp/let (thunk (first (drop 6 info)))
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
    (%cl-check-class class "make-instance")
    (define chain (cl-class-chain class))
    ; An initialize-instance method may read any keyword, so where there is one they are all passed on.
    (define problem (if (has? cl-methods "initialize-instance") nil (cl-initarg-problem class chain given 0)))
    (when problem
      (raise-error (first (drop 2 problem)) :title (first (drop 1 problem)) :blame given :item (first problem)
                   :label (first (drop 3 problem)) :hint (first (drop 4 problem))))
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
  (cl-check-parameters "defmethod" (first (if (keyword? (first more)) (rest more) more)))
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

(define (%cl-reject-method problem)
  (raise-error problem :title "Not for a core generic function" :label "a core generic function cannot take this"
               :hint "Use a name of your own, or specialise only on core types."
               :exception (new System.ArgumentException problem)))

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
      `(%cl-reject-method ,problem)
      `(lisp/defmethod ,name ,(map (lambda (p) (if (and (list? p) (not (equals (str (first (rest p))) "t")))
                                                  (list (first p) (cl-core-type (first (rest p))))
                                                  (cl-param-name p)))
                                   parameters)
         ,@(cl-body body)))))

(define (cl-add-method! name qualifier specialisers method)
  (do
    (define others (filter (lambda (m) (not (and (equals (first m) qualifier) (equals (str (first (rest m))) (str specialisers)))))
                           (get cl-methods name (list))))
    (put! cl-methods name (concat others (list (list qualifier specialisers method))))))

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

(define (cl-no-method name args)
  (do
    (define message (str "no applicable method for " name " with arguments " (join " " (map pr-str args))))
    (define takes (map (lambda (m) (str "(" (join " " (map (lambda (s) (if (nil? s) "t" s)) (first (rest m)))) ")"))
                       (filter (lambda (m) (equals (first m) "")) (get cl-methods name (list)))))
    (raise-error message :title "No applicable method"
                 :label (str "no method of " name " takes (" (join " " (map (lambda (a) (str (first (cl-types a)))) args)) ")")
                 :hint (str (if (empty? takes) (str name " has no primary method. ") (str name " has methods for " (join " and " takes) ". "))
                            "Add a defmethod for these arguments.")
                 :exception (new System.ArgumentException message))))

(define (cl-no-next name)
  (do
    (define message (str "call-next-method: no next method for " name))
    (raise-error message :title "No next method" :label "there is no method after this one"
                 :hint "Ask (next-method-p) before calling it."
                 :exception (new System.ArgumentException message))))

(define (cl-dispatch name args primary-required)
  (do
    (define cpls (map cl-cpl args))
    (define applicable
      (sort (lambda (a b) (cl-rank-before? (cl-rank a cpls) (cl-rank b cpls)))
            (filter (lambda (m) (cl-applies? m cpls)) (get cl-methods name (list)))))
    (define (of qualifier) (map (lambda (m) (first (drop 2 m))) (filter (lambda (m) (equals (first m) qualifier)) applicable)))
    (define primary (of ""))
    (if (and primary-required (empty? primary))
      (cl-no-method name args)
      nil)
    (define no-next (lambda (a) (cl-no-next name)))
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
