(defmacro twice (x) (declare (shap x)) `(do ,x ,x))
