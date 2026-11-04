using System;
using System.Collections.Generic;

namespace LambdaDiagrams
{
    // Source macros only: these definitions contain no numeric primitives.
    public static class ChurchLibrary
    {
        static readonly Dictionary<string, string> Definitions = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "add", @"\m n f x.m f (n f x)" },
            { "multiply", @"\m n f.m (n f)" },
            { "power", @"\m n f x.n m f x" },
            { "successor", @"\n f x.f (n f x)" },
            { "predecessor", @"\n f x.n (\g h.h (g f)) (\u.x) (\u.u)" },
            { "subtract", @"\m n.n predecessor m" },
            { "true", @"\t f.t" },
            { "false", @"\t f.f" },
            { "zero", @"\f x.x" },
            { "iszero", @"\n.n (\x.false) true" },
            { "lessEqual", @"\m n.iszero (subtract m n)" },
            { "fix", @"\f.(\x.f (x x)) (\x.f (x x))" },
            { "divide", @"fix (\r m n.(lessEqual n m) (successor (r (subtract m n) n)) zero)" },
            { "modulo", @"fix (\r m n.(lessEqual n m) (r (subtract m n) n) m)" },
            { "negate", @"\n p.p zero n" },
            { "pair", @"\a b p.p a b" },
            { "first", @"\p.p true" },
            { "second", @"\p.p false" }
        };
        public static bool TryExpand(string name, out Term term)
        {
            string source;
            if (!Definitions.TryGetValue(name, out source)) { term = null; return false; }
            term = Parser.Parse(source); return true;
        }
        public static bool Contains(string name) { return Definitions.ContainsKey(name); }
        public static string Operator(string symbol)
        {
            switch (symbol)
            {
                case "+": return "add";
                case "-": return "subtract";
                case "*": return "multiply";
                case "/": return "divide";
                case "%": return "modulo";
                case "^": return "power";
                default: throw new FormatException("Unknown arithmetic operator.");
            }
        }
    }
}
