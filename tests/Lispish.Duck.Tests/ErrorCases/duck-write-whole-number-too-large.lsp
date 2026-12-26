(require lispish.frames :as f)
(require lispish.duck :as duck)

(def ids (f/columns :id (vector 1000000000000000000000000000000000000000)))
(duck/write-parquet ids "too-large-ids.parquet")
