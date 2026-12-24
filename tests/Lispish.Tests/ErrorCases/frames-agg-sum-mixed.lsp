(require lispish.frames :as f)
(f/agg (f/columns :a #(1 "two")) :s (sum :a))
