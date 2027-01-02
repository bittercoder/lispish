(defn scale [(g :type (fn [Double] Double))] :returns Double
  (g 9007199254740993))
(scale (fn [x] x))
