(try
  (.Substring "ab" 9)
  (catch (System.ArgumentOutOfRangeException "startIndex" 1) e 2))
