(module acme.lacks (export reach))
(defmacro reach () `(require acme.lacks.other))
