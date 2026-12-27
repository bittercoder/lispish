(defmacro across [bindings body]
  (declare (shape (:in-turn name source :when :let) body))
  body)
(across [x (list 1) :while true] x)
