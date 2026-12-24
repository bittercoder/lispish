(require lispish.frames :as f)
(require lispish.duck :as duck)

(duck/sql "select ? + ?" :params #(1))
