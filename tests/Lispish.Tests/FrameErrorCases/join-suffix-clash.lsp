(require lispish.frames :as f)
(define t (f/columns :fruit #("apple" "pear") :units #(1 2)))
(f/join (f/columns :k #(1) :a #(1) :a-right #(1)) (f/columns :k #(1) :a #(2)) :on :k)
