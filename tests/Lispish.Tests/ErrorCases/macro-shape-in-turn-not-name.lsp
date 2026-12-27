(defmacro across [bindings body]
  (declare (shape (:in-turn name source :when :let) body))
  body)
(across [1 (list 1 2)] 1)
