(require lispish.frames :as f)
(define df (f/columns :units #(1 2)))
(f/column (to-chan (list {:units 1})) :units)
