;; title: LINQ
;; description: Pass functions to Where, OrderBy, GroupBy, Sum and more.
;; topic: .NET
;; icon: linq.svg

(def words (list "fig" "apple" "kiwi" "banana" "cherry" "date"))

; A function works wherever .NET expects a delegate
(def long-words (.Where words (fn [(w :type String)] (> (count w) 3))))
(map identity (expect (Seq String) long-words))

(map identity (.OrderBy words (fn [(w :type String)] (count w))))

; Each group has a Key, and holds its items
(doseq [group (.GroupBy words (fn [(w :type String)] (count w)))]
  (println (.Key group) "letters:" (join ", " group)))

(.First words (fn [(w :type String)] (> (count w) 4)))
(.Sum words (fn [(w :type String)] (count w)))
