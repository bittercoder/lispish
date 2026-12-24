(require lispish.frames :as f)
(define (make prices)
  (f/columns :fruit #("apple" "pear") :price prices))
(make #(1))
