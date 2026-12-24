(require lispish.frames :as f)
(define df (f/columns :units #(1 2)))
(await (f/from-chan (to-chan (list {:units 1} 5))))
