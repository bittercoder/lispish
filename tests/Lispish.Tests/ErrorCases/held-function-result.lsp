(defn apply-once [(step :type (fn [Integer] Integer))] :returns Integer
  (step 1))

(defn label [(n :type Integer)] :returns String
  (str "item " n))

(apply-once label)
