(defrecord r [(x :type BigInteger)])
(System.Text.Json.JsonSerializer:Deserialize<r> "{\"X\":\"a\"}")
