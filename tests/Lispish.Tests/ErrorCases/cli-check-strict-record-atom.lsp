(language :types :strict)
(defrecord Box [(cell :type (Atom Integer))])
(defn pass [(counter :type Atom)] :returns Any (Box counter))
