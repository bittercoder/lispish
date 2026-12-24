(require lispish.frames :as f)
(define prices #(0.50M))
(f/columns :fruit #("apple" "pear") :price prices)
