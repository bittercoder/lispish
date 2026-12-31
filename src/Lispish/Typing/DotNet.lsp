; What members of .NET do, by the rules of Appendix H of the types design. An editor runs those that are pure while code
; is typed, so only a member that neither calls what it is given, nor makes something of any size that is asked for, as
; padding and formatting do, is listed as pure.

(declare-dotnet System.String
  (member Concat :effect :pure)
  (member Contains :effect :pure)
  (member EndsWith :effect :pure)
  (member IndexOf :effect :pure)
  (member IsNullOrEmpty :effect :pure)
  (member IsNullOrWhiteSpace :effect :pure)
  (member Join :effect :pure)
  (member LastIndexOf :effect :pure)
  (member Split :effect :pure)
  (member StartsWith :effect :pure)
  (member Substring :effect :pure)
  (member ToLower :effect :pure)
  (member ToLowerInvariant :effect :pure)
  (member ToUpper :effect :pure)
  (member ToUpperInvariant :effect :pure)
  (member Trim :effect :pure)
  (member TrimEnd :effect :pure)
  (member TrimStart :effect :pure)
  (member Length :effect :pure))

(declare-dotnet System.Math
  :effect :pure)

(declare-dotnet System.Char
  (member IsDigit :effect :pure)
  (member IsLetter :effect :pure)
  (member IsLetterOrDigit :effect :pure)
  (member IsLower :effect :pure)
  (member IsUpper :effect :pure)
  (member IsWhiteSpace :effect :pure)
  (member ToLower :effect :pure)
  (member ToUpper :effect :pure))

(declare-dotnet System.Environment
  (member GetEnvironmentVariable :effect :reads))

(declare-dotnet System.Collections.Generic.List<T>
  (member Add :effect :effects)
  (member Clear :effect :effects)
  (member Contains :effect :reads)
  (member Count :effect :reads)
  (member ForEach [action] :effect (of action))
  (member Remove :effect :effects))
