(require lispish.frames :as f)
(def sales (f/columns :fruit ["apple" "pear"] :units [1 nil]))
(expect (Frame (open {:units Int64})) sales)
