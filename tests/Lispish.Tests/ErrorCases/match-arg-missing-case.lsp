(defn f [(as :type (one-of :n :s))]
  :returns (match-arg as :n Int32)
  1)
