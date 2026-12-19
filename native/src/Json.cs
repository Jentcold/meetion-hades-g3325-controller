// Small JSON helpers: reading with the built-in JavaScriptSerializer, writing in the same layout
// Python's json.dumps(indent=1) uses, so both apps read each other's files.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Web.Script.Serialization;

namespace Hades;

public static class Json
{
    public static object Parse(string text)
    {
        var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 200 };
        return js.DeserializeObject(text);
    }

    public static Dictionary<string, object> Obj(object o) =>
        o as Dictionary<string, object> ?? throw new FormatException("expected a JSON object");

    public static object[] Arr(object o) => o switch
    {
        object[] a => a,
        ArrayList l => l.ToArray(),
        _ => throw new FormatException("expected a JSON array"),
    };

    public static object Get(Dictionary<string, object> d, string key, object fallback = null) =>
        d.TryGetValue(key, out var v) ? v : fallback;

    public static int Int(object o) => o switch
    {
        int i => i,
        long l => checked((int)l),
        decimal m => (int)m,
        double x => (int)x,
        bool b => b ? 1 : 0,
        string s => int.Parse(s, CultureInfo.InvariantCulture),
        _ => throw new FormatException("expected a number"),
    };

    public static long Long(object o) => o switch
    {
        int i => i,
        long l => l,
        decimal m => (long)m,
        double x => (long)x,
        string s => long.Parse(s, CultureInfo.InvariantCulture),
        _ => throw new FormatException("expected a number"),
    };

    public static double Num(object o) => o switch
    {
        int i => i,
        long l => l,
        decimal m => (double)m,
        double x => x,
        string s => double.Parse(s, CultureInfo.InvariantCulture),
        _ => throw new FormatException("expected a number"),
    };

    public static bool Bool(object o) => o switch
    {
        bool b => b,
        int i => i != 0,
        _ => throw new FormatException("expected true/false"),
    };

    public static string Str(object o) => o as string ?? throw new FormatException("expected text");

    // -- writing ------------------------------------------------------------------------------
    public static string Write(object value)
    {
        var sb = new StringBuilder();
        WriteValue(sb, value, 0);
        return sb.ToString();
    }

    static void Indent(StringBuilder sb, int level) { sb.Append('\n'); sb.Append(' ', level); }

    static void WriteValue(StringBuilder sb, object v, int level)
    {
        switch (v)
        {
            case null: sb.Append("null"); break;
            case string s: WriteString(sb, s); break;
            case bool b: sb.Append(b ? "true" : "false"); break;
            case int or long or short or byte: sb.Append(Convert.ToString(v, CultureInfo.InvariantCulture)); break;
            case double d: sb.Append(d.ToString("R", CultureInfo.InvariantCulture)); break;
            case decimal m: sb.Append(m.ToString(CultureInfo.InvariantCulture)); break;
            case IDictionary dict:
            {
                if (dict.Count == 0) { sb.Append("{}"); break; }
                sb.Append('{');
                bool first = true;
                foreach (DictionaryEntry e in dict)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    Indent(sb, level + 1);
                    WriteString(sb, Convert.ToString(e.Key, CultureInfo.InvariantCulture));
                    sb.Append(": ");
                    WriteValue(sb, e.Value, level + 1);
                }
                Indent(sb, level);
                sb.Append('}');
                break;
            }
            case IEnumerable list:
            {
                var items = new List<object>();
                foreach (var x in list) items.Add(x);
                if (items.Count == 0) { sb.Append("[]"); break; }
                sb.Append('[');
                for (int i = 0; i < items.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    Indent(sb, level + 1);
                    WriteValue(sb, items[i], level + 1);
                }
                Indent(sb, level);
                sb.Append(']');
                break;
            }
            default: throw new FormatException($"can't write {v.GetType().Name} as JSON");
        }
    }

    static void WriteString(StringBuilder sb, string s)
    {
        sb.Append('"');
        foreach (char c in s)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (c < 0x20 || c > 0x7e) sb.Append("\\u").Append(((int)c).ToString("x4"));
                    else sb.Append(c);
                    break;
            }
        }
        sb.Append('"');
    }

    /// <summary>An ordered JSON object (keys keep the order they were added in).</summary>
    public static System.Collections.Specialized.OrderedDictionary O(params object[] kv)
    {
        var d = new System.Collections.Specialized.OrderedDictionary();
        for (int i = 0; i < kv.Length; i += 2) d[kv[i]] = kv[i + 1];
        return d;
    }
}
