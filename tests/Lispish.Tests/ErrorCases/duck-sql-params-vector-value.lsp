(require lispish.frames :as f)
(require lispish.duck :as duck)

(duck/sql "select $ids" :params {:ids #(1 2)})
