(require lispish.frames :as f)
(f/write (f/columns :a #(1)) "fruit" :format "text/csv; charset=iso-8859-1")
