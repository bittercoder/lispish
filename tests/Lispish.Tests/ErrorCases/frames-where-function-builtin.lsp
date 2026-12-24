(require lispish.frames :as f)
(define t (f/columns :units #(1 2)))
(f/where t abs)
