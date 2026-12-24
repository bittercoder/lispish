(require lispish.frames :as f)
(f/parse-csv "name,qty\n" :max-record 0)
