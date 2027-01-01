; A coffee shop, where orders share a stock room and a till. See site/transactions.md.

(def menu {:espresso {:price 3 :recipe {:beans 1}}
           :latte {:price 5 :recipe {:beans 1 :milk 1}}})

(deftype Stock (Map Keyword Integer))
(deftype Sales (Map Keyword Integer))

(def stock (tref {:beans 3 :milk 1}))
(def till (tref 0))
(def sold (tref {:espresso 0 :latte 0}))

; An agent writes the journal. Its entries are sent only if the transaction that sends them commits.
(def journal (agent []))

(defn has? [(shelf :type Stock) (recipe :type Stock)] :returns Boolean
  (every? (fn [(ingredient :type Keyword)] (>= (expect Integer (get shelf ingredient)) (expect Integer (get recipe ingredient))))
          (keys recipe)))

(defn use-up [(shelf :type Stock) (recipe :type Stock)] :returns Stock
  (reduce (fn [(left :type Stock) (ingredient :type Keyword)]
            (assoc left ingredient (- (expect Integer (get left ingredient)) (expect Integer (get recipe ingredient)))))
          shelf
          (keys recipe)))

(defn add-one [(counts :type Sales) (drink :type Keyword)] :returns Sales
  (assoc counts drink (inc (expect Integer (get counts drink)))))

; Call it inside dosync. It takes the ingredients and the money together, or waits until the stock room can supply it.
(defn make [(drink :type Keyword)] :returns Keyword
  (let [{:keys [price recipe]} (get menu drink)]
    (when (not (has? (expect Stock @stock) recipe))
      (retry))
    (swap! stock use-up recipe)
    ; Every order adds to these two, and none of them reads them, so commute! lets them all commit.
    (commute! till + price)
    (commute! sold add-one drink)
    (send journal conj drink)
    drink))

(defn order [(drink :type Keyword)] :returns System.Threading.Tasks.Task<object>
  (dosync-async (make drink)))

(defn restock [(beans :type Integer) (milk :type Integer)] :returns nil
  (dosync
    (swap! stock assoc :beans (+ (expect Integer (get @stock :beans)) beans))
    (swap! stock assoc :milk (+ (expect Integer (get @stock :milk)) milk)))
  nil)

; Five orders at once, with beans for three and milk for one. The rest wait for the delivery.
(def waiting (list (order :latte) (order :latte) (order :espresso) (order :latte) (order :espresso)))

(restock 2 2)
(doseq [each waiting] (await each))
(await journal)

(println "Sold:" (get @sold :latte) "lattes and" (get @sold :espresso) "espressos")
(println "Takings:" @till)
(println "Stock:" (get @stock :beans) "beans and" (get @stock :milk) "milk")
(println "Journal entries:" (count (expect (Seq Keyword) @journal)))

; A second choice: a latte if it can be made now, and otherwise an espresso.
(restock 1 0)
(println "A latte, or else:" (await (dosync-async (or-else (make :latte) (make :espresso)))))

; A time limit: there are no beans left, and no delivery is coming.
(println "One more:" (await (dosync-async (or-else (make :espresso)
                                                   (after 100 :sold-out)))))
