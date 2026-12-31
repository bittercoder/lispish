(defn f [(as :type (one-of :n))]
  :returns (match-arg as :n Int32 :s String)
  1)
