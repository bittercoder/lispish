(defmacro broken [] (list (symbol "define") (list 5 (symbol "x")) (symbol "x")))
(broken)
