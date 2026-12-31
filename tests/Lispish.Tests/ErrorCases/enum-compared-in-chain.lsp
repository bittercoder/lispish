(defenum Colour :red :green)
(defn hue [(h :type Colour)] h)
(def wanted :gren)
(println (= (hue :green) (hue :green) wanted))
