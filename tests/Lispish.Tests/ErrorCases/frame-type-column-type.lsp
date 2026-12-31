(require lispish.frames :as f)
(def sales (f/columns :fruit ["apple" "pear"] :units [1 nil]))
(defn total [(df :type (Frame (open {:units String})))] df)
(total sales)
