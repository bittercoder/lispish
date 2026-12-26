(needs sequences)

; (if-let (name value) then else) binds name for then, if value is true.
(defmacro if-let ((name value) then & else)
  "Binds name to the value, and evaluates then with it if the value is true, and otherwise else."
  (declare (shape ((:name name) (:outside value)) then &optional (:outside else)
                  (:example (if-let (x (first items)) x :none))))
  `(let (value# ,value)
     (if value#
         (let (,name value#) ,then)
         ,@else)))

(defmacro when-let ((name value) & body)
  "Binds name to the value, and evaluates the body with it if the value is true, and otherwise gives nil."
  (declare (shape ((:name name) (:outside value)) & body
                  (:example (when-let (x (first items)) (println x)))))
  `(if-let (,name ,value) (do ,@body)))

; (case x value result... default) compares x with each value, which is not evaluated. A list of values matches any
; of them. With no match and no default it throws NoMatchingClause.
(defexception NoMatchingClause :base System.ArgumentException (Value))

(defmacro case (x & clauses)
  "Compares x with each value, which is not evaluated, and gives the result of the one that matches. A list of values matches any of them. A last form with no value is the default. With no match and no default it throws NoMatchingClause."
  (let (value (gensym "case")
        test (lambda (constant)
               (if (list? constant)
                   `(or ,@(map (lambda (item) `(equals ,value ',item)) constant))
                   `(equals ,value ',constant)))
        build (lambda (remaining)
                (cond (empty? remaining)
                      `(throw (new NoMatchingClause
                                   (System.String:Concat "case: no clause matches " (pr-str ,value))
                                   ,value))
                      (empty? (rest remaining)) (first remaining)
                      :else `(if ,(test (first remaining))
                                 ,(second remaining)
                                 ,(build (rest (rest remaining)))))))
    `(let (,value ,x) ,(build clauses))))

; (doseq (x coll) body...) evaluates the body for each item of coll in turn.
(defmacro doseq ((x coll) & body)
  "Evaluates the body for each item of coll in turn, with x bound to it."
  (declare (shape ((:name x) (:outside coll)) & body
                  (:example (doseq (x items) (println x)))))
  (if (awaits? `(let (,x nil) ,@body))
      `(let (loop# (async-lambda (items#)
                     (unless (empty? items#)
                       (let (,x (first items#)) ,@body)
                       (await (loop# (rest items#))))))
         (await (loop# (cached-seq (%walkable ,coll "doseq")))))
      `(let (loop# (lambda (items#)
                     (unless (empty? items#)
                       (let (,x (first items#)) ,@body)
                       (loop# (rest items#)))))
         (loop# (cached-seq (%walkable ,coll "doseq"))))))
