(require lispish.frames :as f)
(require lispish.duck :as duck)

(System.IO.File:WriteAllText "damaged.parquet" "PAR1 not really PAR1")
(duck/read-parquet "damaged.parquet")
