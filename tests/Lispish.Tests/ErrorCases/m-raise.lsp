(defmacro m (x) (raise-error "m needs a name" :hint "Write (m name)."))
(m 5)
