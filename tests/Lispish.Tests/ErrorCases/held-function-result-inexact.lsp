(defn scale [(g :type (fn [] Double))] :returns Double
  (g))
(scale (fn [] 9007199254740993))
