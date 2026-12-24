(require lispish.frames :as f)
(define s (f/columns :fruit #("a") :units #(1)))
(f/column s :unit)
