(defenum Colour (:red "stop") (:green "go"))
(defn paint [(colour :type Colour)] colour)
(paint :gren)
