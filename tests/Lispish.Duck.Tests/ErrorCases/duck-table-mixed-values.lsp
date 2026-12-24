(require lispish.frames :as f)
(require lispish.duck :as duck)

(define sales (f/columns :units #(3 "five")))
(duck/sql "select * from sales" {"sales" sales})
