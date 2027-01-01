using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace BoonOverlay
{
    // Read declarations only. Never evaluate script functions or spawn a Lua process.
    internal sealed class GameTable
    {
        internal readonly Dictionary<string,object> Fields = new Dictionary<string,object>();
        internal readonly List<object> Items = new List<object>();
        internal object this[string key] => Fields.TryGetValue(key, out var value) ? value : null;
        internal GameTable Child(string key) => this[key] as GameTable;
        internal double? Number(string key) => this[key] as double?;
        internal string Text(string key) => this[key] as string;
        internal IEnumerable<string> Names(string key) => Child(key)?.Items.OfType<string>() ?? Enumerable.Empty<string>();
        internal static string Format(double? value) => value?.ToString("0.###", CultureInfo.InvariantCulture) ?? "?";
        internal IEnumerable<GameTable> Rows => Items.OfType<GameTable>();

        // All fields used here are direct fields, or inherited from an explicitly named parent.
        internal object Get(string key, Dictionary<string,GameTable> definitions, int depth = 0)
        {
            if (Fields.ContainsKey(key)) return this[key];
            if (depth > 12) return null;
            var parents = Text("InheritFrom") ?? Text("Inherit");
            foreach (var parent in parents == null ? Names("InheritFrom") : new[] {parents})
                if (definitions.TryGetValue(parent, out var p) && p.Get(key, definitions, depth+1) is object value) return value;
            return null;
        }

        static readonly Regex Token = new Regex(
            @"--\[\[[\s\S]*?\]\]|--[^\r\n]*|//[^\r\n]*|/\*[\s\S]*?\*/|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'|[a-zA-Z_][\w.]*|-?(?:\d+\.?\d*|\.\d+)(?:[eE][-+]?\d+)?|\S",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);
        sealed class Reader
        {
            readonly string[] words;
            readonly bool sjson;
            int at;
            string Peek(int offset = 0) => at+offset < words.Length ? words[at+offset] : "";
            static string Clean(string token) => token.Trim('"','\'');
            bool Eat(string token) { if (Peek() != token) return false; at++; return true; }
            internal Reader(string data, bool json)
            {
                sjson = json;
                words = Token.Matches(data).Cast<Match>().Select(m=>m.Value)
                    .Where(t=>!t.StartsWith("--",StringComparison.Ordinal) && !t.StartsWith("//",StringComparison.Ordinal) &&
                        !t.StartsWith("/*",StringComparison.Ordinal)).ToArray();
            }

            object Read(int depth)
            {
                if (depth > 96 || at >= words.Length) throw new InvalidDataException(L.Get("table.depth"));
                string token = words[at++];
                if (token == "{" || token == "[")
                {
                    var t = new GameTable();
                    while (!Eat(token == "{" ? "}" : "]"))
                    {
                        if (at >= words.Length) throw new InvalidDataException(L.Get("table.unclosed"));
                        if (Eat(",") || Eat(";")) continue;
                        string key = null;
                        if (!sjson && Peek()=="[" && Peek(2)=="]" && Peek(3)=="=")
                        { key = Clean(Peek(1)); at += 4; }
                        else if (Peek(1)=="=" || (sjson && Peek(1)==":")) { key=Clean(Peek()); at+=2; }
                        object value = Read(depth+1);
                        if (!sjson && Peek()!="," && Peek()!=";" && Peek()!="}")
                        {
                            // Expressions, function calls and computed fields are unknown. Do not keep a numeric prefix.
                            int nesting=0;
                            while (at < words.Length && (nesting>0 || (Peek()!="," && Peek()!=";" && Peek()!="}")))
                            {
                                string part=words[at++];
                                if (part=="(" || part=="{" || part=="[") nesting++;
                                if (part==")" || part=="}" || part=="]") nesting--;
                            }
                            value=null;
                        }
                        if (key == null) t.Items.Add(value); else t.Fields[key] = value;
                    }
                    return t;
                }
                if (double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out var n))
                {
                    if (!sjson && Peek()=="/" && double.TryParse(Peek(1),NumberStyles.Float,CultureInfo.InvariantCulture,out double d) && d!=0)
                    { at+=2; n/=d; }
                    return n;
                }
                if (token=="true" || token=="false") return token=="true";
                return Clean(token);
            }

            internal GameTable Parse()
            {
                if (sjson)
                {
                    if (Peek()=="{" || Peek()=="[") return (GameTable)Read(0);
                    var data = new GameTable();
                    while (at < words.Length)
                    {
                        string key = Clean(words[at++]);
                        if (Eat("=") || Eat(":")) data.Fields[key]=Read(0);
                    }
                    return data;
                }
                var root = new GameTable();
                while (at < words.Length)
                {
                    string key = words[at++];
                    if (key=="OverwriteTableKeys" && Peek()=="(" && Peek(2)=="," && Peek(3)=="{")
                    {
                        key=Peek(1); at+=3;
                        var child=(GameTable)Read(0);
                        if (root.Child(key) is GameTable previous)
                            foreach (var field in child.Fields) previous.Fields[field.Key]=field.Value;
                        else root.Fields[key]=child;
                    }
                    else if (Eat("=") && (Peek()=="{" || key=="ConstantsData.MinimumDifficulty"))
                        root.Fields[key]=Read(0);
                }
                return root;
            }
        }

        internal static GameTable Parse(string source, bool sjson = false) => new Reader(source, sjson).Parse();
    }
}
