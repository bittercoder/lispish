(require lispish.frames :as f)
(f/batch 2 (f/group-by (f/lazy (f/columns :qty #(1))) :qty))
