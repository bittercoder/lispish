(defunion IntOrText long string)
(match (new IntOrText 5)
  (long n) n)
