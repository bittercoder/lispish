(needs logic)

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
  (lambda (& args) (not (apply f args))))

; ((comp f g) x) is (f (g x)).
(define (comp & fs)
  "Makes a function from functions: ((comp f g) x) is (f (g x))."
  (cond (empty? fs) identity
        (empty? (rest fs)) (first fs)
        :else (let (f (first fs)
                    g (apply comp (rest fs)))
                (lambda (& args) (f (apply g args))))))

; f with its first arguments already given.
(define (partial f & given)
  "Makes f with its first arguments already given."
  (lambda (& args) (apply f `(,@given ,@args))))
