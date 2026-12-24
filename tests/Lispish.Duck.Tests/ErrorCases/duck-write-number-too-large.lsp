(require lispish.frames :as f)
(require lispish.duck :as duck)

(define sales (f/columns :price #(10000000000000000000000000000M 0.0000000000000000000000000001M)))
(duck/write-parquet sales "too-large.parquet")
