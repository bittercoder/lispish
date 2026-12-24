(require lispish.frames :as f)
(f/sink (f/group-by (f/lazy (f/columns :qty #(1))) :qty) "out.csv")
