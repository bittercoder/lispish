(needs logic errors)

(define (identity x)
  "Gives x."
  x)

; A function that gives x whatever it is called with.
(define (constantly x)
  "Makes a function that gives x whatever it is called with."
  (lambda (& ignored) x))

; The opposite of a predicate.
(define (complement f)
  "Makes a function that gives the opposite of what f gives."
  (check-arg f (%function? f) "a function")
  (lambda (& args) (not (apply f args))))

; ((comp f g) x) is (f (g x)).
(define (comp & fs)
  "Makes a function from functions: ((comp f g) x) is (f (g x))."
  (%check-each fs f (%function? f) "a function")
  (%comp fs))

(define (%comp fs)
  (cond (empty? fs) identity
        (empty? (rest fs)) (first fs)
        :else (let (f (first fs)
                    g (%comp (rest fs)))
                (lambda (& args) (f (apply g args))))))

; f with its first arguments already given.
(define (partial f & given)
  "Makes f with its first arguments already given."
  (check-arg f (%function? f) "a function")
  (lambda (& args) (apply f `(,@given ,@args))))
