(require lispish.frames :as f)
(f/parse-csv "a,b\n1" :short-rows :truncate)
