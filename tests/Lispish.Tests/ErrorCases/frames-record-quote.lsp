(require lispish.frames :as f)
(f/parse-csv "name,qty\n\"apple,3\npear,4\n" :max-record 10)
