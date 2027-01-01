(language :types :strict)
(defenum Colour :red :green)
(defn name-of [(c :type Colour)] :returns String
  (match c :red "R"))
