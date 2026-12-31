(defrecord Order [(total :type Decimal)])
(defrecord Customer [(name :type String)])

(defn ship [(order :type Order)] order)

(defn send-all [(people :type (List Customer))]
  (map ship people))
