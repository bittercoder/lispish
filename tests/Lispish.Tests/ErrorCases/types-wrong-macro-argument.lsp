(defmacro named [(x :type Symbol)] `(quote ~x))
(named "a")
