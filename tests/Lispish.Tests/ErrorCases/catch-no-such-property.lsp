(try
  (.Substring "ab" 9)
  (catch (System.ArgumentOutOfRangeException :Nope 1) e 2))
