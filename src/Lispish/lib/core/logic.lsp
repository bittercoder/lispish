(define (not x)
  "True if x is false or nil, and otherwise false."
  (if x false true))

; nil? is true only of nil, and not of the empty list. The Common Lisp null, which is true of both, is in the lispish.common-lisp module.
(define (nil? x)
  "True only of nil."
  (equals x nil))

(define (not= & args)
  "True unless all the arguments are equal, as = would say."
  (not (apply = args)))

(define (!= & args)
  "The same as not=, spelled as in C#."
  (apply not= args))

; Whether exactly one of the two is true.
(define (xor a b)
  "True if exactly one of the two is true."
  (if a (not b) (if b true false)))
