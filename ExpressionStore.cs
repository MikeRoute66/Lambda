using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Xml;

namespace LambdaDiagrams
{
    public sealed class ExpressionStore
    {
        readonly string path;
        readonly object gate = new object();
        Dictionary<string, string> entries = new Dictionary<string, string>(StringComparer.Ordinal);
        public ExpressionStore(string file)
        {
            path = file;
            if (!File.Exists(path)) return;
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
            var document = new XmlDocument { XmlResolver = null };
            using (var reader = XmlReader.Create(path, settings)) document.Load(reader);
            if (document.DocumentElement == null || document.DocumentElement.Name != "expressions") throw new FormatException("Invalid saved-expression file.");
            foreach (XmlNode node in document.DocumentElement.ChildNodes)
            {
                if (node.Name != "expression" || node.Attributes["name"] == null) throw new FormatException("Invalid saved-expression entry.");
                string name = node.Attributes["name"].Value; ValidateName(name);
                entries.Add(name, node.InnerText);
            }
            Validate(entries);
        }
        public static void ValidateName(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Length > 64 || !(char.IsLetter(name[0]) || name[0] == '_')) throw new FormatException("Use a name starting with a letter or underscore (up to 64 characters).");
            foreach (char c in name) if (c == 'λ' || !(char.IsLetterOrDigit(c) || c == '_' || c == '\'')) throw new FormatException("Names may contain letters, digits, underscores, and apostrophes.");
            if (ChurchLibrary.Contains(name)) throw new FormatException("That name belongs to the Church toolbox. Choose a custom name.");
        }
        static void Validate(Dictionary<string, string> candidate)
        {
            var resolver = new AliasResolver(candidate);
            foreach (string name in candidate.Keys) resolver.Resolve(name);
        }
        public Dictionary<string, string> Snapshot() { lock (gate) return new Dictionary<string, string>(entries, StringComparer.Ordinal); }
        public void Save(string name, string expression)
        {
            ValidateName(name);
            lock (gate)
            {
                var candidate = new Dictionary<string, string>(entries, StringComparer.Ordinal); candidate[name] = expression;
                Validate(candidate); Persist(candidate); entries = candidate;
            }
        }
        public void Delete(string name)
        {
            lock (gate)
            {
                if (!entries.ContainsKey(name)) throw new FormatException("Saved name not found.");
                foreach (var entry in entries)
                    if (entry.Key != name && AliasResolver.FreeNames(Parser.Parse(entry.Value)).Contains(name))
                        throw new FormatException("This name is used by '" + entry.Key + "'. Update or delete that definition first.");
                var candidate = new Dictionary<string, string>(entries, StringComparer.Ordinal); candidate.Remove(name);
                Persist(candidate); entries = candidate;
            }
        }
        void Persist(Dictionary<string, string> candidate)
        {
            string folder = Path.GetDirectoryName(Path.GetFullPath(path)); Directory.CreateDirectory(folder);
            string temporary = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var writer = XmlWriter.Create(temporary, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true }))
                {
                    writer.WriteStartElement("expressions");
                    foreach (var entry in candidate) { writer.WriteStartElement("expression"); writer.WriteAttributeString("name", entry.Key); writer.WriteString(entry.Value); writer.WriteEndElement(); }
                    writer.WriteEndElement();
                }
                if (File.Exists(path)) File.Replace(temporary, path, null); else File.Move(temporary, path);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
    }

    // Expand named expressions hygienically, including definitions with free
    // variables. A surrounding binder is renamed rather than capturing them.
    public sealed class AliasResolver
    {
        readonly IDictionary<string, string> sources;
        readonly Dictionary<string, Term> parsed = new Dictionary<string, Term>();
        readonly Dictionary<string, Term> resolved = new Dictionary<string, Term>();
        readonly HashSet<string> resolving = new HashSet<string>();
        readonly HashSet<string> used = new HashSet<string>();
        int fresh;
        public AliasResolver(IDictionary<string, string> definitions)
        {
            sources = definitions;
            foreach (var entry in definitions) { Term term = Parser.Parse(entry.Value); parsed.Add(entry.Key, term); Collect(term, used); used.Add(entry.Key); }
        }
        static void Guard(int depth) { if (depth > 180) throw new FormatException("Saved-expression expansion exceeds the nesting limit of 180."); }
        static void Collect(Term term, HashSet<string> names)
        {
            var v = term as Variable; if (v != null) { names.Add(v.Name); return; }
            var l = term as Abstraction; if (l != null) { names.Add(l.Name); Collect(l.Body, names); return; }
            var a = (Application)term; Collect(a.Function, names); Collect(a.Argument, names);
        }
        public static HashSet<string> FreeNames(Term term)
        {
            var v = term as Variable; if (v != null) return new HashSet<string> { v.Name };
            var l = term as Abstraction;
            if (l != null) { var result = FreeNames(l.Body); result.Remove(l.Name); return result; }
            var a = (Application)term; var names = FreeNames(a.Function); names.UnionWith(FreeNames(a.Argument)); return names;
        }
        public static void ValidateTree(Term term)
        {
            int count = 0; var pending = new Stack<KeyValuePair<Term, int>>(); pending.Push(new KeyValuePair<Term, int>(term, 0));
            while (pending.Count > 0)
            {
                var item = pending.Pop(); Term node = item.Key; Guard(item.Value);
                if (++count > 100000) throw new FormatException("Expression exceeds 100,000 nodes.");
                var l = node as Abstraction; if (l != null) pending.Push(new KeyValuePair<Term, int>(l.Body, item.Value + 1));
                var a = node as Application; if (a != null) { pending.Push(new KeyValuePair<Term, int>(a.Function, item.Value + 1)); pending.Push(new KeyValuePair<Term, int>(a.Argument, item.Value + 1)); }
            }
        }
        public Term Resolve(string name)
        {
            Term term;
            if (resolved.TryGetValue(name, out term)) return term;
            if (resolving.Count >= 64 || !resolving.Add(name)) throw new FormatException("Saved definitions contain a cycle or exceed 64 dependency levels: " + name);
            try { term = Expand(parsed[name], new HashSet<string>(), 0); ValidateTree(term); resolved.Add(name, term); return term; }
            finally { resolving.Remove(name); }
        }
        public Term Expand(Term term)
        {
            Collect(term, used); Term result = Expand(term, new HashSet<string>(), 0); ValidateTree(result); return result;
        }
        string Fresh() { string name; do { name = "_saved" + fresh++; } while (!used.Add(name)); return name; }
        static Term Rename(Term term, string name, string replacement)
        {
            var v = term as Variable; if (v != null) return v.Name == name ? new Variable(replacement) : v;
            var l = term as Abstraction; if (l != null) return l.Name == name ? l : new Abstraction(l.Name, Rename(l.Body, name, replacement));
            var a = (Application)term; return new Application(Rename(a.Function, name, replacement), Rename(a.Argument, name, replacement));
        }
        Term Expand(Term term, HashSet<string> bound, int depth)
        {
            Guard(depth);
            var v = term as Variable;
            if (v != null) return !bound.Contains(v.Name) && sources.ContainsKey(v.Name) ? Resolve(v.Name) : v;
            var l = term as Abstraction;
            if (l != null)
            {
                string name = l.Name; Term body = l.Body;
                foreach (string free in FreeNames(body))
                    if (free != name && !bound.Contains(free) && sources.ContainsKey(free) && FreeNames(Resolve(free)).Contains(name))
                    { string replacement = Fresh(); body = Rename(body, name, replacement); name = replacement; break; }
                var inner = new HashSet<string>(bound); inner.Add(name);
                return new Abstraction(name, Expand(body, inner, depth + 1));
            }
            var a = (Application)term;
            return new Application(Expand(a.Function, bound, depth + 1), Expand(a.Argument, bound, depth + 1));
        }
    }
}
