(require lispish.frames :as f)
(f/parse-csv "name,qty\na very long name,3\n" :max-record 10)
