; The definitions every program starts with. They are evaluated, in order, when an Evaluator is created, so a
; definition can use only the built-ins and what is above it.
;
; New capabilities belong here when they can be written in Lispish, with macros and .NET interop. C# is for what
; cannot be.

(defmacro when (test & body)
  `(if ,test (do ,@body)))

(defmacro unless (test & body)
  `(if ,test nil (do ,@body)))

; (-> x (f a) g) is (g (f x a)): each step takes what came before as its first argument.
(defmacro -> (x & steps)
  (if (empty? steps)
      x
      (let (step (first steps))
        `(-> ,(if (list? step) `(,(first step) ,x ,@(rest step)) (list step x))
             ,@(rest steps)))))

; Like ->, but as the last argument.
(defmacro ->> (x & steps)
  (if (empty? steps)
      x
      (let (step (first steps))
        `(->> ,(if (list? step) `(,@step ,x) (list step x))
              ,@(rest steps)))))

; Does each step to x, as -> would, and gives back x. Useful for setting up a .NET object.
(defmacro doto (x & steps)
  (let (target (gensym "doto"))
    `(let (,target ,x)
       ,@(map (lambda (step)
                (if (list? step) `(,(first step) ,target ,@(rest step)) (list step target)))
              steps)
       ,target)))

; (dotimes (i n) body...) evaluates the body with i counting up from 0 to n - 1.
(defmacro dotimes ((i n) & body)
  `(let (limit# ,n
         loop# (lambda (,i)
                 (when (< ,i limit#)
                   ,@body
                   (loop# (+ ,i 1)))))
     (loop# 0)))
