(defn draw [&key (theme :light :type (one-of :light :dark))] theme)
(draw :theme :drak)
