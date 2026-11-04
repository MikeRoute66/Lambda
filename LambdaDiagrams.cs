using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.IO;
using System.Security;
using System.Text;

namespace LambdaDiagrams
{
    public abstract class Term { }
    public sealed class Variable : Term { public string Name; public Variable(string name) { Name = name; } }
    public sealed class Abstraction : Term { public string Name; public Term Body; public Abstraction(string name, Term body) { Name = name; Body = body; } }
    public sealed class Application : Term { public Term Function, Argument; public Application(Term f, Term a) { Function = f; Argument = a; } }

    public sealed class Parser
    {
        readonly string source;
        int position, depth, nodes;
        readonly List<string> bound = new List<string>();
        Parser(string text) { source = text; }
        public static Term Parse(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) throw new FormatException("Enter a lambda expression.");
            if (text.Length > 1000000) throw new FormatException("Please use at most 1,000,000 characters.");
            var parser = new Parser(text);
            Term result = parser.Expression();
            parser.Space();
            if (parser.position != text.Length) parser.Fail("Unexpected character");
            AliasResolver.ValidateTree(result);
            return result;
        }
        public static Term Parse(string text, IDictionary<string, string> definitions)
        {
            Term term = Parse(text);
            return definitions.Count == 0 ? term : new AliasResolver(definitions).Expand(term);
        }
        void Space() { while (position < source.Length && char.IsWhiteSpace(source[position])) position++; }
        void Fail(string message) { throw new FormatException(message + " at character " + (position + 1) + "."); }
        bool StartsAtom() { Space(); return position < source.Length && (source[position] == '(' || source[position] == '\\' || source[position] == 'λ' || char.IsLetter(source[position]) || source[position] == '_' || "+-*/%^".IndexOf(source[position]) >= 0 || Digit(source[position]) || (source[position] == '.' && position + 1 < source.Length && Digit(source[position + 1]))); }
        static bool Digit(char c) { return c >= '0' && c <= '9'; }
        Term V(string name) { Count(); return new Variable(name); }
        Term A(Term f, Term x) { Count(); return new Application(f, x); }
        Term L(string name, Term body) { Count(); return new Abstraction(name, body); }
        Term Natural(BigInteger value)
        {
            // Small numerals use the familiar normal form. Large ones use closed
            // doubling/successor combinators, so diagram size grows with bit count.
            if (value <= 32)
            {
                Term body = V("x");
                for (int i = 0; i < (int)value; i++) body = A(V("f"), body);
                return L("f", L("x", body));
            }
            var bits = new List<bool>();
            while (value > 0) { bits.Add(!value.IsEven); value >>= 1; }
            Term numeral = Natural(BigInteger.One);
            for (int i = bits.Count - 2; i >= 0; i--)
            {
                Term twice = L("n", L("f", L("x", A(A(V("n"), V("f")), A(A(V("n"), V("f")), V("x"))))));
                numeral = A(twice, numeral);
                if (bits[i])
                {
                    Term successor = L("n", L("f", L("x", A(V("f"), A(A(V("n"), V("f")), V("x"))))));
                    numeral = A(successor, numeral);
                }
            }
            return numeral;
        }
        Term Encode(NumericValue value, bool signed)
        {
            Term number = Natural(BigInteger.Abs(value.Numerator));
            if (value.Denominator.IsOne && !signed && value.Numerator.Sign >= 0) return number;
            Term zero = Natural(BigInteger.Zero);
            Term pair = A(A(V("p"), value.Numerator.Sign < 0 ? zero : number), value.Numerator.Sign < 0 ? number : zero);
            if (!value.Denominator.IsOne) pair = A(pair, Natural(value.Denominator));
            return L("p", pair);
        }
        Term Integer()
        {
            int start = position;
            while (position < source.Length && Digit(source[position])) position++;
            int fraction = 0;
            if (position < source.Length && source[position] == '.')
            {
                position++; int fractionStart = position;
                while (position < source.Length && Digit(source[position])) position++;
                fraction = position - fractionStart;
                if (fraction == 0) Fail("Expected digits after the decimal point");
            }
            if (position < source.Length && (char.IsLetterOrDigit(source[position]) || source[position] == '_' || source[position] == '\'' || source[position] == '.')) Fail("Separate an integer from the next term with whitespace or parentheses");
            string digits = source.Substring(start, position - start).Replace(".", "").TrimStart('0');
            if (digits.Length > 100 || fraction > 100) Fail("Number exceeds the 100-digit numeric limit");
            BigInteger magnitude = digits.Length == 0 ? BigInteger.Zero : BigInteger.Parse(digits, CultureInfo.InvariantCulture);
            return Encode(new NumericValue(magnitude, BigInteger.Pow(10, fraction)), false);
        }
        string Name()
        {
            Space(); int start = position;
            if (position >= source.Length || !(char.IsLetter(source[position]) || source[position] == '_') || source[position] == 'λ') Fail("Expected a variable name");
            position++;
            while (position < source.Length && (char.IsLetterOrDigit(source[position]) || source[position] == '_' || source[position] == '\'') && source[position] != 'λ') position++;
            return source.Substring(start, position - start);
        }
        Term Expression()
        {
            if (++depth > 180) Fail("Expression nesting exceeds the supported limit of 180");
            if (!StartsAtom()) Fail("Expected a variable, operator, abstraction, or parenthesized expression");
            Term result = Atom();
            while (StartsAtom()) result = A(result, Atom());
            depth--; return result;
        }
        void CountExpansion(Term term)
        {
            Count();
            var lambda = term as Abstraction;
            if (lambda != null) CountExpansion(lambda.Body);
            var app = term as Application;
            if (app != null) { CountExpansion(app.Function); CountExpansion(app.Argument); }
        }
        Term Macro(string name)
        {
            Term term;
            if (!ChurchLibrary.TryExpand(name, out term)) throw new FormatException("Unknown Church definition: " + name);
            CountExpansion(term); return term;
        }
        void Count() { if (++nodes > 100000) Fail("Expression exceeds the supported limit of 100,000 nodes"); }
        Term Atom()
        {
            Space(); char c = source[position];
            // An attached minus is part of a numeric literal. A separated '-'
            // is always the subtraction function, just like every other symbol.
            if (c == '-' && position + 1 < source.Length && (Digit(source[position + 1]) || (source[position + 1] == '.' && position + 2 < source.Length && Digit(source[position + 2]))))
            { position++; return A(Macro("negate"), Integer()); }
            if ("+-*/%^".IndexOf(c) >= 0) { position++; return Macro(ChurchLibrary.Operator(c.ToString())); }
            if (Digit(c) || c == '.') return Integer();
            if (c == '(')
            {
                position++; Space();
                if (position < source.Length && "+-*/%^".IndexOf(source[position]) >= 0)
                {
                    int mark = position; string symbol = source[position++].ToString(); Space();
                    if (position < source.Length && source[position] == ')') { position++; return Macro(ChurchLibrary.Operator(symbol)); }
                    position = mark;
                }
                Term result = Expression(); Space();
                if (position >= source.Length || source[position] != ')') Fail("Expected ')'");
                position++; return result;
            }
            if (c == 'λ' || c == '\\')
            {
                position++; var names = new List<string>(); names.Add(Name()); Space();
                while (position < source.Length && source[position] != '.') { names.Add(Name()); Space(); }
                if (position >= source.Length) Fail("Expected '.' after abstraction parameters");
                position++; bound.AddRange(names); Term body = Expression();
                bound.RemoveRange(bound.Count - names.Count, names.Count);
                for (int i = names.Count - 1; i >= 0; i--) body = L(names[i], body);
                return body;
            }
            string name = Name(); Term expanded;
            if (!bound.Contains(name) && ChurchLibrary.TryExpand(name, out expanded)) { CountExpansion(expanded); return expanded; }
            return V(name);
        }
    }

    public sealed class Stroke
    {
        public string Node, Part;
        public float X1, Y1, X2, Y2;
        public Stroke(float x1, float y1, float x2, float y2) { X1 = x1; Y1 = y1; X2 = x2; Y2 = y2; }
    }
    public sealed class Label
    {
        public string Node;
        public float X, Y; public string Text;
        public Label(float x, float y, string text) { X = x; Y = y; Text = text; }
    }
    public sealed class Diagram
    {
        public readonly List<Stroke> Lines = new List<Stroke>();
        public readonly List<Label> Labels = new List<Label>();
        public float Width, Height;
        float nextX = 45;
        sealed class Box { public float Left, Right, Root, Bottom; }
        sealed class Binding { public string Name; public float Y; }
        readonly List<Binding> bindings = new List<Binding>();
        void Line(string node, string part, float x1, float y1, float x2, float y2) { Lines.Add(new Stroke(x1, y1, x2, y2) { Node = node, Part = part }); }
        public static Diagram Create(Term term)
        {
            var result = new Diagram(); Box box = result.Layout(term, 48, "r");
            result.Line("r", "output", box.Root, box.Bottom, box.Root, box.Bottom + 22);
            result.Width = Math.Max(220, result.nextX + 15); result.Height = box.Bottom + 55;
            return result;
        }
        Box Layout(Term term, float top, string path)
        {
            var variable = term as Variable;
            if (variable != null)
            {
                float x = nextX; nextX += 60;
                float start = 25; bool bound = false;
                for (int i = bindings.Count - 1; i >= 0; i--) if (bindings[i].Name == variable.Name) { start = bindings[i].Y; bound = true; break; }
                Line(path, "variable", x, start, x, top + 25);
                if (!bound) Labels.Add(new Label(x - 5, 5, variable.Name) { Node = path });
                return new Box { Left = x - 18, Right = x + 18, Root = x, Bottom = top + 25 };
            }
            var abstraction = term as Abstraction;
            if (abstraction != null)
            {
                bindings.Add(new Binding { Name = abstraction.Name, Y = top });
                Box body = Layout(abstraction.Body, top + 34, path + "b"); bindings.RemoveAt(bindings.Count - 1);
                Line(path, "binder", body.Left, top, body.Right, top);
                return body;
            }
            var application = (Application)term;
            Box left = Layout(application.Function, top, path + "f"), right = Layout(application.Argument, top, path + "a");
            float bottom = Math.Max(left.Bottom, right.Bottom) + 30;
            Line(path, "left", left.Root, left.Bottom, left.Root, bottom); Line(path, "right", right.Root, right.Bottom, right.Root, bottom);
            Line(path, "link", left.Root, bottom, right.Root, bottom);
            return new Box { Left = left.Left, Right = right.Right, Root = left.Root, Bottom = bottom };
        }
        public string Svg()
        {
            var s = new StringBuilder();
            s.AppendFormat(CultureInfo.InvariantCulture, "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {0} {1}\" role=\"img\"><title>Tromp lambda diagram</title><rect width=\"100%\" height=\"100%\" fill=\"#000000\"/><g stroke=\"#ffffff\" stroke-width=\"2.5\" stroke-linecap=\"square\">", Width, Height);
            foreach (var l in Lines) s.AppendFormat(CultureInfo.InvariantCulture, "<line data-node=\"{4}\" data-part=\"{5}\" x1=\"{0}\" y1=\"{1}\" x2=\"{2}\" y2=\"{3}\"/>", l.X1, l.Y1, l.X2, l.Y2, l.Node, l.Part);
            s.Append("</g><g font-family=\"monospace\" font-size=\"13\" fill=\"#ffffff\">");
            foreach (var l in Labels) s.AppendFormat(CultureInfo.InvariantCulture, "<text data-node=\"{3}\" data-part=\"label\" x=\"{0}\" y=\"{1}\">{2}</text>", l.X, l.Y + 13, SecurityElement.Escape(l.Text), l.Node);
            return s.Append("</g></svg>").ToString();
        }
    }

}
