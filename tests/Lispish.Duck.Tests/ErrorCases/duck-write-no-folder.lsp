(require lispish.frames :as f)
(require lispish.duck :as duck)

(define sales (f/columns :units #(3 5)))
(duck/write-parquet sales "no-such-folder/sales.parquet")
