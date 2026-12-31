(defenum Colour :red :green)
(defn hue [(h :type Colour)] h)
(println (case (hue :green) :gren 1 2))
