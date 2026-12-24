(require lispish.frames :as f)
(define s (f/columns :fruit #("a") :units #(1)))
(f/where s (> :fruit 1))
