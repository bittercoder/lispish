(require lispish.frames :as f)
(require lispish.duck :as duck)

(def sales (f/columns :units [3 5]))
(f/sink (f/lazy sales) "sales.parquet")
