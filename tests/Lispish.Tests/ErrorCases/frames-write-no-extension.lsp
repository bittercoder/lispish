(require lispish.frames :as f)
(define fruit (f/columns :fruit #("apple")))
(f/write fruit "fruit")
