(require lispish.frames :as f)
(f/parse-csv "a\n1" :types {:a :integer})
