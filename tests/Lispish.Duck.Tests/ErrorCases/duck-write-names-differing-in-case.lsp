(require lispish.frames :as f)
(require lispish.duck :as duck)

(duck/write-parquet (f/columns :total #(1) :Total #(2)) "case.parquet")
