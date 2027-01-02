(defn cheaper? [(price :type Decimal) (limit :type Double)] :returns Boolean
  (< price limit))
