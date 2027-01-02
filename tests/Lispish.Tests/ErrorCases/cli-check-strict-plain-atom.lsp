(language :types :strict)
(defn ints [(a :type (Atom Integer))] :returns Any a)
(defn pass [(counter :type Atom)] :returns Any (ints counter))
