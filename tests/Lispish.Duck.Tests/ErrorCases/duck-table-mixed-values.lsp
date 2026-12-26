(require lispish.frames :as f)
(require lispish.duck :as duck)

(def sales (f/columns :units [3 "five"]))
(duck/sql "select * from sales" {"sales" sales})
