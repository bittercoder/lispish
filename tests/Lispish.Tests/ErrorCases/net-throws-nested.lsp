(define (parse-all xs) (map (lambda (x) (System.Int32:Parse x)) xs))
(println (parse-all (list "1" "two")))
