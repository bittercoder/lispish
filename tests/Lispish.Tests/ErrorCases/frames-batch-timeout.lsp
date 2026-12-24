(require lispish.frames :as f)
(define df (f/columns :units #(1 2)))
(f/batch 2 :timeout 0 df)
