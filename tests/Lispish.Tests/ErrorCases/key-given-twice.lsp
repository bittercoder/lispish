(require lispish.frames :as f)
(def t (f/parse-csv "a\n1" :infer true :infer false))
