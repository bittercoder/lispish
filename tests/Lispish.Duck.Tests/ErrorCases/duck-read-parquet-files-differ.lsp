(require lispish.frames :as f)
(require lispish.duck :as duck)

(duck/write-parquet (f/columns :units #(3)) "mixed-1.parquet")
(duck/write-parquet (f/columns :units #("five")) "mixed-2.parquet")
(duck/read-parquet "mixed-?.parquet")
