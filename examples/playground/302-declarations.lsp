;; title: Declare .NET effects
;; description: Say what a .NET method does, so that Lispish knows.
;; topic: .NET
;; icon: dotnet.svg

(declare-dotnet-assembly "System.Private.CoreLib" :versions "[10.0,)")
(declare-dotnet System.Guid
  (member NewGuid :effect :effects))

(defn fresh [] :returns System.Guid (expect System.Guid (System.Guid:NewGuid)))
(defn shout [(s :type String)] :returns String (.ToUpper s))

(println (:effect (effect-of fresh)))
(println (:effect (effect-of shout)))
