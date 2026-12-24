(require lispish.frames :as f)
(f/sink (f/columns :qty #(1)) "no-such-folder/out.csv")
