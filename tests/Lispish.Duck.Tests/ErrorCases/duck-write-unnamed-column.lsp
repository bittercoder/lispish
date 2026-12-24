(require lispish.frames :as f)
(require lispish.duck :as duck)

(duck/write-parquet (f/columns "" #(1 2)) "unnamed.parquet")
