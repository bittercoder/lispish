(require lispish.frames :as f)
(require lispish.duck :as duck)

(define rows (-> (f/from (map (lambda (i) {:i i}) (range 30000)))
                 f/lazy
                 (f/with :size (if (> :i 19999) "big" 1))))
(duck/sql "select * from rows" {"rows" rows})
