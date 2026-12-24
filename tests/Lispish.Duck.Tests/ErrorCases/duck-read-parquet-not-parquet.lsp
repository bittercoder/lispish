(require lispish.frames :as f)
(require lispish.duck :as duck)

(System.IO.File:WriteAllText "text.parquet" "units\n3\n")
(duck/read-parquet "text.parquet")
