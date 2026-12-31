(defn name [] :returns String "Ada")

(defn total [(prices :type (Vector Integer))] (count prices))

(total [3 (name)])
