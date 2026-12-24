(require lispish.frames :as f)
(require lispish.duck :as duck)
(define (size i) (if (> i 19999) "big" 1))
(define rows (-> (f/from (map (lambda (i) {:i i}) (range 30000)))
                 f/lazy
                 (f/with :size (size :i))))
(duck/sql "select * from rows" {"rows" rows})
