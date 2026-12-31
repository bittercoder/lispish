(deftype Order {:id Int32 :total Decimal})
(deftype Totals (Pick Order total))
