(require lispish.frames :as f)
(-> :fruit
    (f/columns #("apple" "pear") :price #(1)))
