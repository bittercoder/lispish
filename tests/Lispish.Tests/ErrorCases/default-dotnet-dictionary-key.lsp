(import System.Collections.Generic)
(def ages (new System.Collections.Generic.Dictionary<string,int>))
(.GetValueOrDefault ages :ada 0)
