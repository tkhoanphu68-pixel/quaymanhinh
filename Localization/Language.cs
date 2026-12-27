using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

// One bundled, offline dictionary shared by the .NET 8 app and .NET 4.8
// installer. Keys are English source strings; unknown strings safely fall back.
internal static class L
{
    internal sealed class Language
    {
        public readonly string Code, Name;
        public Language(string code, string name) { Code = code; Name = name; }
        public override string ToString() { return Name + "  (" + Code + ")"; }
    }

    static readonly Dictionary<string, Dictionary<string, string>> dictionaries =
        new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
    static readonly List<Language> languages = new List<Language>();
    public static IReadOnlyList<Language> Languages { get { return languages; } }
    public static string Current { get; private set; } = "en";
    public static string FilePath { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ScreenRec", "language.txt"); } }

    static L()
    {
        LoadTable("core.txt", 2);
        LoadTable("update.txt", 1);
        LoadTable("extra.txt", 1);
        LoadTable("content.txt", 1);
        LoadTable("v4.txt", 1);
    }

    static void LoadTable(string name, int offset)
    {
        using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("ScreenRec.Localization." + name))
        {
            if (stream == null) throw new InvalidDataException("Missing language resource " + name);
            using (var reader = new StreamReader(stream, Encoding.UTF8))
            {
                string line;
                string[] keys = null;
                while ((line = reader.ReadLine()) != null)
                {
                    if (string.IsNullOrWhiteSpace(line) || line.StartsWith("#")) continue;
                    var cells = line.Split('|');
                    if (keys == null)
                    {
                        if (cells[0] != "en") throw new InvalidDataException("Language table must start with English.");
                        keys = cells.Skip(offset).ToArray();
                    }
                    if (cells.Length != keys.Length + offset) throw new InvalidDataException("Wrong translation count: " + cells[0] + "/" + name);
                    Dictionary<string, string> map;
                    if (!dictionaries.TryGetValue(cells[0], out map))
                    {
                        if (offset != 2) throw new InvalidDataException("Unknown language " + cells[0]);
                        map = new Dictionary<string, string>(StringComparer.Ordinal);
                        dictionaries.Add(cells[0], map);
                        languages.Add(new Language(cells[0], cells[1]));
                    }
                    for (int i = 0; i < keys.Length; ++i)
                        if (!string.IsNullOrWhiteSpace(cells[i + offset])) map[keys[i]] = cells[i + offset];
                }
            }
        }
    }

    public static string T(string key, string code = null)
    {
        if (key == null) return "";
        Dictionary<string, string> map;
        string value;
        return dictionaries.TryGetValue(code ?? Current, out map) && map.TryGetValue(key, out value) ? value : key;
    }

    public static string Name(string code)
    {
        var language = languages.FirstOrDefault(x => string.Equals(x.Code, code, StringComparison.OrdinalIgnoreCase));
        return language == null ? "English" : language.Name;
    }

    public static bool IsRtl(string code = null)
    {
        switch (code ?? Current) { case "ar": case "he": case "fa": case "ur": return true; default: return false; }
    }

    public static string Normalize(string code)
    {
        if (string.IsNullOrWhiteSpace(code)) return "en";
        code = code.Trim().Replace('_', '-');
        var exact = languages.FirstOrDefault(l => l.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
        if (exact != null) return exact.Code;
        string c = code.ToLowerInvariant();
        if (c == "zh" || c.StartsWith("zh-"))
            return c.Contains("hant") || c.EndsWith("-tw") || c.EndsWith("-hk") || c.EndsWith("-mo") ? "zh-Hant" : "zh-Hans";
        if (c == "pt" || c.StartsWith("pt-")) return "pt-BR";
        if (c == "no" || c.StartsWith("no-")) return "nb";
        string parent = c.Split('-')[0];
        exact = languages.FirstOrDefault(l => l.Code.Equals(parent, StringComparison.OrdinalIgnoreCase));
        return exact == null ? "en" : exact.Code;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern int GetUserDefaultLocaleName(StringBuilder name, int count);

    public static string SavedOrSystem()
    {
        try
        {
            if (File.Exists(FilePath)) return Normalize(File.ReadAllText(FilePath, Encoding.UTF8));
            var buffer = new StringBuilder(85);
            if (GetUserDefaultLocaleName(buffer, buffer.Capacity) > 0) return Normalize(buffer.ToString());
        }
        catch { }
        return Normalize(CultureInfo.CurrentUICulture.Name);
    }

    public static void Use(string code) { Current = Normalize(code); }

    public static bool Save(string code)
    {
        string temp = null;
        try
        {
            string path = FilePath;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(temp, Normalize(code), new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
            return true;
        }
        catch { return false; }
        finally { if (temp != null) try { File.Delete(temp); } catch { } }
    }
}
