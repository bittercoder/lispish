(require lispish.frames :as f)
(define t (f/columns :fruit #("apple" "pear") :units #(1 2)))
(f/to-json (f/columns :a (vector (new System.IO.MemoryStream))))
