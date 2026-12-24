(require lispish.frames :as f)
(f/sink (f/columns :qty #(1)) "out.csv" :batch 0)
