(defclass Room (property Seats Int32))
(def room (new Room))
(set! (.Seats room) "ten")
