(require lispish.frames :as f)
(require lispish.duck :as duck)

(define sales (f/columns :units #(3 5)))
(duck/sql "select * from sales where units > $min" {"sales" sales} :param {:min 3})
