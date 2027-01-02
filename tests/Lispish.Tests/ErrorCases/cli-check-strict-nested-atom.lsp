(language :types :strict)
(defn nested [(v :type (Vector (Atom Integer)))] :returns Any v)
(defn pass [(counters :type (Vector Atom))] :returns Any (nested counters))
