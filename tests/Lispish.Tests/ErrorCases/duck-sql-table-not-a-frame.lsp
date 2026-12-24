(require lispish.frames :as f)
(require lispish.duck :as duck)

(duck/sql "select * from sales" {"sales" #(3 5)})
