// BFME - Mixed Army (SuM2 mod tool, local)
// Windows tool for The Battle for Middle-earth II (patch BT2DC 1.09 v3.1):
//  - Troop limit (command points) in gamedata.ini and in the campaign mission scripts
//  - Unlimited fortresses
//  - "Army 2" column in skirmish (replaces Handicap): the second faction adds two of its builders,
//    "All factions" adds one builder of every faction
// Game data goes into a separate override archive "!!!_MixedArmyTool.big" plus language files in lang\.
// For "Army 2" game.dat is patched as well (only the known 1.09 Singleplayer Addon version;
// backup as game.dat.mixedarmy-original). "Restore original" undoes everything.
// Files of versions before 1.4.0 (!!!_Kommandopunkte.big, *zzz_Kommandopunkte.big, game.dat.kp-original)
// are still recognized and replaced.
//
// Command line (no window):  --apply [--dir PATH] [--start N] [--max N] [--ai] [--forts] [--combos] [--no-troops]
//                            --remove [--dir PATH]
//                            --export TARGETDIR [same options as --apply]  (files for the workshop, game folder stays untouched)

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

class ModOptions
{
    public bool Troops = true;
    public int Start = 1000, Max = 10000;
    public bool Ai = false;
    public bool Forts = true;
    public bool Combos = true;

    public string Serialize()
    {
        return "Troops=" + Troops + "\r\nStart=" + Start + "\r\nMax=" + Max + "\r\nAi=" + Ai +
               "\r\nForts=" + Forts + "\r\nCombos=" + Combos + "\r\n";
    }

    public static ModOptions Parse(string s)
    {
        var o = new ModOptions();
        foreach (var line in s.Split('\n'))
        {
            var kv = line.Trim().Split(new[] { '=' }, 2);
            if (kv.Length != 2) continue;
            string k = kv[0].Trim(), v = kv[1].Trim();
            int n; bool b;
            if (k == "Start" && int.TryParse(v, out n)) o.Start = n;
            else if (k == "Max" && int.TryParse(v, out n)) o.Max = n;
            else if (bool.TryParse(v, out b))
            {
                if (k == "Troops") o.Troops = b;
                else if (k == "Ai") o.Ai = b;
                else if (k == "Forts") o.Forts = b;
                else if (k == "Combos") o.Combos = b;
            }
        }
        return o;
    }
}

static class Program
{
    public const string ModFile = "!!!_MixedArmyTool.big";
    // In the lang folder the alphabetically LAST file wins -> "zzz" instead of "!!!"
    public const string LangModSuffix = "zzz_MixedArmyTool.big";
    // Names used before 1.4.0; still recognized so older installs can be updated and removed
    public const string LegacyModFile = "!!!_Kommandopunkte.big";
    public const string LegacyLangModSuffix = "zzz_Kommandopunkte.big";

    // Own archive in the game folder or lang folder (current or old name)
    public static bool IsOwnArchive(string file)
    {
        string n = Path.GetFileName(file);
        return n.Equals(ModFile, StringComparison.OrdinalIgnoreCase) || n.Equals(LegacyModFile, StringComparison.OrdinalIgnoreCase)
            || n.EndsWith(LangModSuffix, StringComparison.OrdinalIgnoreCase) || n.EndsWith(LegacyLangModSuffix, StringComparison.OrdinalIgnoreCase);
    }

    // Installed archive: current name, else the old one, else null
    public static string InstalledModFile(string dir)
    {
        foreach (var f in new[] { ModFile, LegacyModFile })
            if (File.Exists(Path.Combine(dir, f))) return Path.Combine(dir, f);
        return null;
    }

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length > 0) return Cli(args);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new MainForm());
        return 0;
    }

    static int Cli(string[] args)
    {
        var a = args.Select(x => x.ToLowerInvariant()).ToList();
        string dir = null, export = null;
        var o = new ModOptions { Ai = false, Forts = false, Combos = false };
        for (int i = 0; i < args.Length; i++)
        {
            string x = a[i];
            if (x == "--dir" && i + 1 < args.Length) dir = args[++i];
            else if (x == "--start" && i + 1 < args.Length) o.Start = int.Parse(args[++i]);
            else if (x == "--max" && i + 1 < args.Length) o.Max = int.Parse(args[++i]);
            else if (x == "--ai") o.Ai = true;
            else if (x == "--forts") o.Forts = true;
            else if (x == "--combos") o.Combos = true;
            else if (x == "--no-troops") o.Troops = false;
            else if (x == "--ignore-running") Patcher.SkipRunCheck = true;
            else if (x == "--export" && i + 1 < args.Length) export = args[++i];
        }
        if (dir == null) dir = Patcher.DetectGameDirs().FirstOrDefault();
        if (dir == null || !Patcher.IsGameDir(dir)) { Console.WriteLine("FEHLER: Spielverzeichnis nicht gefunden."); return 2; }
        try
        {
            if (export != null) Patcher.Apply(dir, o, Console.WriteLine, export);
            else if (a.Contains("--remove")) Patcher.Remove(dir, Console.WriteLine);
            else if (a.Contains("--apply")) Patcher.Apply(dir, o, Console.WriteLine);
            else { Console.WriteLine("Unbekannter Aufruf. --apply oder --remove."); return 2; }
            return 0;
        }
        catch (Exception ex) { Console.WriteLine("FEHLER: " + ex.Message); return 1; }
    }
}

// ---------- Logic ----------

static class Patcher
{
    const string IniPath = "data\\ini\\gamedata.ini";
    const string SettingsPath = "data\\mixed-army-tool\\settings.txt";
    const string LegacySettingsPath = "data\\kommandopunkte-tool\\einstellungen.txt";
    static readonly Encoding Latin1 = Encoding.GetEncoding(28591);

    public static bool SkipRunCheck;

    public static bool GameRunning()
    {
        if (SkipRunCheck) return false;
        foreach (var n in new[] { "lotrbfme2", "lotrbfme2ep1", "game.dat", "game" })
        {
            try
            {
                foreach (var p in Process.GetProcessesByName(n))
                {
                    try { if (n != "game" || p.MainModule.FileName.EndsWith("game.dat", StringComparison.OrdinalIgnoreCase)) return true; }
                    catch { if (n != "game") return true; }
                }
            }
            catch { }
        }
        return false;
    }

    // Saved settings of the currently installed changes (null = nothing installed)
    public static ModOptions ReadInstalled(string dir)
    {
        string p = Program.InstalledModFile(dir);
        if (p == null) return null;
        try
        {
            var d = BigArchive.ReadEntry(p, SettingsPath) ?? BigArchive.ReadEntry(p, LegacySettingsPath);
            if (d != null) return ModOptions.Parse(Latin1.GetString(d));
            // older version without settings file: read values from gamedata.ini
            var ini = BigArchive.ReadEntry(p, IniPath);
            var o = new ModOptions { Forts = false, Combos = false };
            if (ini != null)
            {
                var m = Regex.Match(Latin1.GetString(ini), @"^\s*EvilCommandPoints\s*=\s*(\d+)\s+(\d+)", RegexOptions.Multiline);
                if (m.Success) { o.Start = int.Parse(m.Groups[1].Value); o.Max = int.Parse(m.Groups[2].Value); }
            }
            var names = BigArchive.ReadIndex(p).Select(e => e.Name.ToLowerInvariant()).ToList();
            o.Forts = names.Any(n => n.Contains("fortress"));
            o.Combos = names.Contains("data\\ini\\playertemplate.ini");
            return o;
        }
        catch { return new ModOptions(); }
    }

    public static void Remove(string dir, Action<string> log)
    {
        if (GameRunning()) throw new Exception("Das Spiel laeuft noch. Bitte komplett beenden.");
        DeleteLangMods(dir);
        GameDatPatcher.Remove(dir, log);
        bool any = false;
        foreach (var f in new[] { Program.ModFile, Program.LegacyModFile })
        {
            string p = Path.Combine(dir, f);
            if (!File.Exists(p)) continue;
            try { File.Delete(p); }
            catch (IOException) { throw new Exception("Datei ist gesperrt. Bitte das Spiel komplett beenden."); }
            any = true;
        }
        log(any ? "Entfernt. Das Spiel nutzt wieder die Originalwerte." : "Es war nichts installiert.");
    }

    // export != null: do not touch the game folder, write the finished files into this folder instead
    // (same layout as the game folder, e.g. for a workshop entry in the BFME launcher).
    public static void Apply(string dir, ModOptions o, Action<string> log, string export = null)
    {
        if (!o.Troops && !o.Forts && !o.Combos)
        {
            if (export != null) throw new Exception("Nichts ausgewaehlt.");
            Remove(dir, log); return;
        }
        if (export == null && GameRunning()) throw new Exception("Das Spiel laeuft noch. Bitte komplett beenden, dann erneut anwenden.");
        if (o.Start > o.Max) o.Start = o.Max;
        string target = export ?? dir;
        if (export != null)
        {
            if (Path.GetFullPath(export).TrimEnd('\\').Equals(Path.GetFullPath(dir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                throw new Exception("Der Export-Ordner darf nicht der Spielordner sein.");
            Directory.CreateDirectory(export);
            CleanExport(export);
        }
        // Export: every feature gets its own archive so they can be separate workshop entries.
        // Remember which feature produced which file; two features changing the same file would collide.
        var featOwner = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var overlap = new List<string>();
        Dictionary<string, byte[]> snap = null;
        Action begin = () => snap = new Dictionary<string, byte[]>(outFilesRef[0], StringComparer.OrdinalIgnoreCase);
        Action<string> end = feat =>
        {
            foreach (var kv in outFilesRef[0])
            {
                byte[] old;
                if (!snap.TryGetValue(kv.Key, out old)) featOwner[kv.Key] = feat;
                else if (!ReferenceEquals(old, kv.Value))
                {
                    string prev;
                    if (featOwner.TryGetValue(kv.Key, out prev) && prev != feat) overlap.Add(kv.Key);
                    featOwner[kv.Key] = feat;
                }
            }
        };
        string modPath = Path.Combine(target, Program.ModFile);

        // Load order: the engine takes every file from the alphabetically first .big archive
        var bigs = Directory.GetFiles(dir, "*.big")
            .Where(f => !Program.IsOwnArchive(f))
            .OrderBy(f => Path.GetFileName(f).ToLowerInvariant(), StringComparer.Ordinal)
            .ToList();
        var fullIndex = new Dictionary<string, KeyValuePair<string, BigArchive.Entry>>(StringComparer.OrdinalIgnoreCase);
        foreach (var b in bigs)
        {
            List<BigArchive.Entry> idx;
            try { idx = BigArchive.ReadIndex(b); } catch { continue; }
            foreach (var e in idx)
                if (!fullIndex.ContainsKey(e.Name))
                    fullIndex[e.Name] = new KeyValuePair<string, BigArchive.Entry>(b, e);
        }
        var outFiles = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        outFilesRef[0] = outFiles;
        if (export == null) outFiles[SettingsPath] = Latin1.GetBytes(o.Serialize());

        begin();
        if (o.Troops)
        {
            KeyValuePair<string, BigArchive.Entry> src;
            if (!fullIndex.TryGetValue(IniPath, out src)) throw new Exception("Keine " + IniPath + " gefunden. Ist das das richtige Verzeichnis?");
            log("Truppenlimit: gamedata.ini aus " + Path.GetFileName(src.Key));
            string ini = Latin1.GetString(BigArchive.ReadEntry(src.Key, src.Value));
            var rxPair = new Regex(@"^(?<pre>[ \t]*(?<key>(?:Good|Evil)CommandPoints(?<suf>AI|MP\d)?)[ \t]*=[ \t]*)(?<start>\d+)(?<mid>[ \t]+)(?<max>\d+)", RegexOptions.Multiline);
            var rxLimit = new Regex(@"^(?<pre>[ \t]*(?<key>(?:Good|Evil)CommandPointLimit)[ \t]*=[ \t]*)(?<val>\d+)", RegexOptions.Multiline);
            int changed = 0;
            ini = rxPair.Replace(ini, m =>
            {
                if (m.Groups["suf"].Value.Equals("AI", StringComparison.OrdinalIgnoreCase) && !o.Ai) return m.Value;
                int ns = Math.Max(int.Parse(m.Groups["start"].Value), o.Start), nm = Math.Max(int.Parse(m.Groups["max"].Value), o.Max);
                if (ns > nm) ns = nm;
                changed++;
                return m.Groups["pre"].Value + ns + m.Groups["mid"].Value + nm;
            });
            ini = rxLimit.Replace(ini, m => { changed++; return m.Groups["pre"].Value + Math.Max(int.Parse(m.Groups["val"].Value), o.Max); });
            if (changed == 0) throw new Exception("Keine Kommandopunkt-Eintraege in der gamedata.ini gefunden.");
            outFiles[IniPath] = Latin1.GetBytes(ini);
            log("  Start " + o.Start + " / Maximum " + o.Max + (o.Ai ? " (auch KI)" : ""));

            // Mission scripts (OVERRIDE_PLAYER_COMMAND_POINTS) override gamedata.ini in the campaign
            log("Durchsuche Missions-Maps...");
            int mapsChanged = 0, actions = 0;
            foreach (var kv in fullIndex.Where(k => k.Key.EndsWith(".map", StringComparison.OrdinalIgnoreCase)).OrderBy(k => k.Key))
            {
                byte[] map;
                try { map = BigArchive.ReadEntry(kv.Value.Key, kv.Value.Value); } catch { continue; }
                var l = new List<string>();
                int n = MapPatcher.Patch(map, o.Start, o.Max, o.Ai, l);
                if (n > 0) { outFiles[kv.Value.Value.Name] = map; mapsChanged++; actions += n; }
            }
            log("  " + mapsChanged + " Missionen angepasst (" + actions + " Skript-Aktionen)");
        }
        end("Troops"); begin();

        if (o.Forts)
        {
            // Original BFME2 has no fortress limit; patch 1.09 introduced it (3, later 2).
            var rxObj = new Regex(@"^[ \t]*(?:Object|ChildObject|ObjectReskin)[ \t]+(\S+)", RegexOptions.Multiline | RegexOptions.IgnoreCase);
            var rxMax = new Regex(@"^([ \t]*)MaxSimultaneousOfType[ \t]*=[^\r\n]*", RegexOptions.Multiline | RegexOptions.IgnoreCase);
            int forts = 0;
            foreach (var kv in fullIndex.Where(k => k.Key.StartsWith(@"data\ini\object\", StringComparison.OrdinalIgnoreCase)
                                                 && k.Key.EndsWith(".ini", StringComparison.OrdinalIgnoreCase)))
            {
                string text;
                try { text = Latin1.GetString(BigArchive.ReadEntry(kv.Value.Key, kv.Value.Value)); } catch { continue; }
                if (text.IndexOf("MaxSimultaneousOfType", StringComparison.OrdinalIgnoreCase) < 0) continue;
                var objs = rxObj.Matches(text).Cast<Match>().ToList();
                int cnt = 0;
                string patched = rxMax.Replace(text, m =>
                {
                    var owner = objs.LastOrDefault(x => x.Index < m.Index);
                    string obj = owner == null ? "" : owner.Groups[1].Value;
                    if (!Regex.IsMatch(obj, @"(Fortress|Citadel)$", RegexOptions.IgnoreCase)) return m.Value;
                    cnt++;
                    return m.Groups[1].Value + "; MaxSimultaneousOfType entfernt (Mixed Army tool): " + m.Value.Trim();
                });
                if (cnt > 0) { outFiles[kv.Value.Value.Name] = Latin1.GetBytes(patched); forts += cnt; }
            }
            log("Festungen unbegrenzt: " + forts + " Limits entfernt");
        }
        end("Forts"); begin();

        if (export == null) DeleteLangMods(dir);
        if (o.Combos)
        {
            string why;
            bool armee2 = GameDatPatcher.CanPatch(dir, out why);
            if (!armee2) log("Hinweis: Spalte \"Armee 2\" nicht moeglich (" + why + ") - kombinierte Voelker kommen stattdessen in die Armee-Liste.");
            log(armee2 ? "Zweite Armee (Spalte \"Armee 2\"):" : "Kombinierte Voelker:");
            var langFiles = FactionCombiner.Build(dir, fullIndex, outFiles, log, armee2);
            if (armee2) GameDatPatcher.Apply(dir, FactionCombiner.TemplateOrder, FactionCombiner.Pairs, log,
                                             export == null ? null : Path.Combine(export, "game.dat"));
            else if (export == null) GameDatPatcher.Remove(dir, log);
            foreach (var lf in langFiles)
            {
                string ln = Path.GetFileName(lf.Key);
                if (export != null) ln = ln.Substring(0, ln.Length - Program.LangModSuffix.Length) + ExportLangSuffix;
                string lp = Path.Combine(target, "lang", ln);
                Directory.CreateDirectory(Path.GetDirectoryName(lp));
                BigArchive.Write(lp, new Dictionary<string, byte[]> { { FactionCombiner.StrPath, lf.Value } });
            }
        }
        else if (export == null) GameDatPatcher.Remove(dir, log);

        end("Combos");
        if (export != null)
        {
            if (overlap.Count > 0)
            {
                CleanExport(export);
                throw new Exception("Diese Funktionen aendern dieselben Dateien und koennen nicht getrennt exportiert werden: "
                    + string.Join(", ", overlap.Distinct().Take(5)) + ". Bitte einzeln exportieren.");
            }
            foreach (var g in outFiles.GroupBy(kv => featOwner[kv.Key]))
                BigArchive.Write(Path.Combine(export, ExportArchives[g.Key]), g.ToDictionary(kv => kv.Key, kv => kv.Value));
            WriteExportInfo(export, o, log);
            return;
        }
        try
        {
            BigArchive.Write(modPath, outFiles);
            // archive of a version before 1.4.0 would override the new one (sorts first)
            string legacy = Path.Combine(dir, Program.LegacyModFile);
            if (File.Exists(legacy)) { File.Delete(legacy); log("  Alte Datei " + Program.LegacyModFile + " ersetzt."); }
        }
        catch (IOException) { throw new Exception("Konnte " + Program.ModFile + " nicht schreiben. Laeuft das Spiel noch?"); }
        log("Fertig. Gilt ab dem naechsten Spielstart (laufende Missionen/Spielstaende behalten alte Werte).");
    }

    // Removes only the files this tool creates in an export folder
    static void CleanExport(string export)
    {
        foreach (var f in ExportArchives.Values.Concat(new[] { Program.ModFile, Program.LegacyModFile, "game.dat", "README.txt", "LIESMICH.txt" }))
            if (File.Exists(Path.Combine(export, f))) File.Delete(Path.Combine(export, f));
        string lang = Path.Combine(export, "lang");
        if (!Directory.Exists(lang)) return;
        foreach (var f in Directory.GetFiles(lang, "*.big").Where(f => Program.IsOwnArchive(f)
                                                                  || f.EndsWith(ExportLangSuffix, StringComparison.OrdinalIgnoreCase)))
            File.Delete(f);
        if (!Directory.EnumerateFileSystemEntries(lang).Any()) Directory.Delete(lang);
    }

    // Archive names for the workshop export (one per feature, so each can be its own workshop entry)
    static readonly Dictionary<string, string> ExportArchives = new Dictionary<string, string>
    {
        { "Troops", "!!!_CommandPoints.big" }, { "Forts", "!!!_UnlimitedFortresses.big" }, { "Combos", "!!!_MixedArmy.big" }
    };
    const string ExportLangSuffix = "zzz_MixedArmy.big";
    static readonly Dictionary<string, byte[]>[] outFilesRef = new Dictionary<string, byte[]>[1];

    static void WriteExportInfo(string export, ModOptions o, Action<string> log)
    {
        var files = ExportArchives.Values.Where(f => File.Exists(Path.Combine(export, f))).ToList();
        if (Directory.Exists(Path.Combine(export, "lang")))
            files.AddRange(Directory.GetFiles(Path.Combine(export, "lang"), "*" + ExportLangSuffix).Select(f => "lang\\" + Path.GetFileName(f)));
        if (File.Exists(Path.Combine(export, "game.dat"))) files.Add("game.dat");
        var sb = new StringBuilder();
        sb.AppendLine("BFME - Mixed Army - workshop files");
        sb.AppendLine("Created: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
        sb.AppendLine("Contents: " + string.Join(", ", new[] {
            o.Troops ? "troop limit " + o.Start + "/" + o.Max + (o.Ai ? " (AI too)" : "") : null,
            o.Forts ? "unlimited fortresses" : null,
            o.Combos ? "Army 2" : null }.Where(x => x != null)));
        sb.AppendLine();
        sb.AppendLine("Files (path relative to the game folder, MD5, size):");
        foreach (var f in files)
        {
            string full = Path.Combine(export, f);
            string md5;
            using (var m = System.Security.Cryptography.MD5.Create()) using (var st = File.OpenRead(full))
                md5 = BitConverter.ToString(m.ComputeHash(st)).Replace("-", "").ToLowerInvariant();
            string lang = f.StartsWith("lang\\", StringComparison.OrdinalIgnoreCase) ? "  (only loaded for this game language)" : "";
            sb.AppendLine("  " + f + "   " + md5 + "   " + new FileInfo(full).Length + " bytes" + lang);
            log("  " + f);
        }
        sb.AppendLine();
        sb.AppendLine("Notes:");
        sb.AppendLine("- Built for patch BT2DC 1.09 v3.1 with the 1.09 Singleplayer Addon (game.dat MD5 c05b449bac520862a259b62fe0ae0b2f).");
        if (files.Contains("game.dat"))
            sb.AppendLine("- game.dat already contains the Singleplayer Addon; do not activate the addon as well (both replace game.dat).");
        sb.AppendLine("- Export again after a patch update, otherwise newer values get overwritten with old ones.");
        sb.AppendLine("- In multiplayer all players need the same files.");
        File.WriteAllText(Path.Combine(export, "README.txt"), sb.ToString(), Encoding.UTF8);
        log("Export fertig: " + export + " (Details in README.txt)");
    }

    static void DeleteLangMods(string dir)
    {
        string lang = Path.Combine(dir, "lang");
        if (!Directory.Exists(lang)) return;
        foreach (var f in Directory.GetFiles(lang, "*.big").Where(Program.IsOwnArchive))
        {
            try { File.Delete(f); }
            catch (IOException) { throw new Exception("Datei " + f + " ist gesperrt. Bitte das Spiel komplett beenden."); }
        }
    }

    public static List<string> DetectGameDirs()
    {
        var candidates = new List<string> { AppDomain.CurrentDomain.BaseDirectory };
        foreach (var key in new[] {
            @"SOFTWARE\WOW6432Node\Electronic Arts\Electronic Arts\The Battle for Middle-earth II",
            @"SOFTWARE\Electronic Arts\Electronic Arts\The Battle for Middle-earth II",
            @"SOFTWARE\WOW6432Node\Electronic Arts\Electronic Arts\The Lord of the Rings, The Rise of the Witch-king",
            @"SOFTWARE\Electronic Arts\Electronic Arts\The Lord of the Rings, The Rise of the Witch-king" })
        {
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(key))
                {
                    var v = k == null ? null : k.GetValue("InstallPath") as string;
                    if (!string.IsNullOrEmpty(v)) candidates.Add(v);
                }
            }
            catch { }
        }
        return candidates.Where(IsGameDir).Select(p => Path.GetFullPath(p).TrimEnd('\\'))
                         .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static bool IsGameDir(string p)
    {
        try
        {
            return Directory.Exists(p)
                && (File.Exists(Path.Combine(p, "lotrbfme2.exe")) || File.Exists(Path.Combine(p, "lotrbfme2ep1.exe")))
                && Directory.GetFiles(p, "*.big").Length > 0;
        }
        catch { return false; }
    }
}

// ---------- Window ----------

class MainForm : Form
{
    ComboBox cbDir = new ComboBox();
    CheckBox chkTroops = new CheckBox(), chkAi = new CheckBox(), chkForts = new CheckBox(), chkCombos = new CheckBox();
    NumericUpDown numStart = new NumericUpDown(), numMax = new NumericUpDown();
    Button btnApply = new Button(), btnRemove = new Button(), btnBrowse = new Button(), btnExport = new Button();
    Label lblStatus = new Label();
    TextBox txtLog = new TextBox();
    System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
    bool busy;

    public MainForm()
    {
        Text = "SuM2 Mod-Tool";
        Font = new Font("Segoe UI", 9.5f);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(560, 560);
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        int y = 14;
        Controls.Add(new Label { Text = "Spielverzeichnis", Left = 16, Top = y, AutoSize = true });
        y += 22;
        cbDir.SetBounds(16, y, 430, 26);
        cbDir.DropDownStyle = ComboBoxStyle.DropDown;
        btnBrowse.Text = "Waehlen...";
        btnBrowse.SetBounds(454, y - 1, 90, 28);
        btnBrowse.Click += (s, e) => Browse();
        cbDir.SelectedIndexChanged += (s, e) => LoadState();
        cbDir.Leave += (s, e) => LoadState();
        Controls.Add(cbDir); Controls.Add(btnBrowse);
        y += 40;

        var grpTroops = new GroupBox { Text = "Truppenlimit (Kommandopunkte)", Left = 12, Top = y, Width = 536, Height = 150 };
        chkTroops.Text = "Truppenlimit anpassen (Gefecht, Kampagne, Ringkrieg)";
        chkTroops.SetBounds(14, 24, 500, 24);
        grpTroops.Controls.Add(chkTroops);
        grpTroops.Controls.Add(new Label { Text = "Startwert:", Left = 34, Top = 58, AutoSize = true });
        numStart.SetBounds(130, 55, 100, 26); numStart.Minimum = 0; numStart.Maximum = 100000; numStart.Increment = 100; numStart.ThousandsSeparator = true;
        grpTroops.Controls.Add(numStart);
        grpTroops.Controls.Add(new Label { Text = "Maximum:", Left = 260, Top = 58, AutoSize = true });
        numMax.SetBounds(340, 55, 100, 26); numMax.Minimum = 1; numMax.Maximum = 100000; numMax.Increment = 500; numMax.ThousandsSeparator = true;
        grpTroops.Controls.Add(numMax);
        grpTroops.Controls.Add(new Label { Text = "Start = Punkte bei Missionsbeginn, Gebaeude erhoehen bis zum Maximum.", Left = 34, Top = 88, AutoSize = true, ForeColor = SystemColors.GrayText });
        chkAi.Text = "Auch fuer die KI erhoehen";
        chkAi.SetBounds(34, 112, 300, 24);
        grpTroops.Controls.Add(chkAi);
        chkTroops.CheckedChanged += (s, e) => { numStart.Enabled = numMax.Enabled = chkAi.Enabled = chkTroops.Checked; };
        numMax.ValueChanged += (s, e) => { if (numStart.Value > numMax.Value) numStart.Value = numMax.Value; };
        numStart.ValueChanged += (s, e) => { if (numStart.Value > numMax.Value) numMax.Value = numStart.Value; };
        Controls.Add(grpTroops);
        y += 160;

        var grpOther = new GroupBox { Text = "Weitere Aenderungen", Left = 12, Top = y, Width = 536, Height = 84 };
        chkForts.Text = "Festungen unbegrenzt bauen (Patch 1.09 erlaubt nur 2)";
        chkForts.SetBounds(14, 24, 500, 24);
        chkCombos.Text = "Zweite Armee im Gefecht (Spalte \"Armee 2\" statt Handicap)";
        chkCombos.SetBounds(14, 50, 500, 24);
        grpOther.Controls.Add(chkForts); grpOther.Controls.Add(chkCombos);
        Controls.Add(grpOther);
        y += 94;

        btnApply.Text = "Anwenden";
        btnApply.SetBounds(16, y, 160, 34);
        btnApply.Click += (s, e) => Run(true);
        btnRemove.Text = "Original wiederherstellen";
        btnRemove.SetBounds(186, y, 200, 34);
        btnRemove.Click += (s, e) => Run(false);
        btnExport.Text = "Workshop-Export...";
        btnExport.SetBounds(396, y, 148, 34);
        btnExport.Click += (s, e) => Export();
        Controls.Add(btnApply); Controls.Add(btnRemove); Controls.Add(btnExport);
        y += 44;

        lblStatus.SetBounds(16, y, 530, 22);
        Controls.Add(lblStatus);
        y += 26;

        txtLog.Multiline = true; txtLog.ReadOnly = true; txtLog.ScrollBars = ScrollBars.Vertical;
        txtLog.SetBounds(16, y, 528, ClientSize.Height - y - 14);
        txtLog.BackColor = SystemColors.Window;
        Controls.Add(txtLog);

        AcceptButton = btnApply;
        foreach (var d in Patcher.DetectGameDirs()) cbDir.Items.Add(d);
        if (cbDir.Items.Count > 0) cbDir.SelectedIndex = 0;
        else Log("Spiel nicht automatisch gefunden - bitte den Ordner mit lotrbfme2.exe waehlen.");
        LoadState();

        timer.Interval = 2000;
        timer.Tick += (s, e) => UpdateStatus();
        timer.Start();
    }

    string Dir { get { return (cbDir.Text ?? "").Trim(); } }

    void Browse()
    {
        using (var dlg = new FolderBrowserDialog())
        {
            dlg.Description = "Installationsordner von Schlacht um Mittelerde 2 (enthaelt lotrbfme2.exe)";
            dlg.ShowNewFolderButton = false;
            if (Patcher.IsGameDir(Dir)) dlg.SelectedPath = Dir;
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            if (!Patcher.IsGameDir(dlg.SelectedPath))
            {
                MessageBox.Show(this, "In diesem Ordner wurde kein SuM2 gefunden (lotrbfme2.exe + .big-Dateien).", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (!cbDir.Items.Contains(dlg.SelectedPath)) cbDir.Items.Add(dlg.SelectedPath);
            cbDir.SelectedItem = dlg.SelectedPath;
        }
    }

    void LoadState()
    {
        var o = Patcher.IsGameDir(Dir) ? Patcher.ReadInstalled(Dir) : null;
        var show = o ?? new ModOptions();
        chkTroops.Checked = o == null || o.Troops;
        numMax.Value = Math.Max(1, Math.Min(100000, show.Max));
        numStart.Value = Math.Max(0, Math.Min((int)numMax.Value, show.Start));
        chkAi.Checked = show.Ai;
        chkForts.Checked = o == null ? true : o.Forts;
        chkCombos.Checked = o == null ? true : o.Combos;
        numStart.Enabled = numMax.Enabled = chkAi.Enabled = chkTroops.Checked;
        UpdateStatus();
    }

    void UpdateStatus()
    {
        if (busy) return;
        bool ok = Patcher.IsGameDir(Dir);
        bool running = Patcher.GameRunning();
        bool installed = ok && Program.InstalledModFile(Dir) != null;
        btnApply.Enabled = ok && !running;
        btnRemove.Enabled = ok && !running && installed;
        btnExport.Enabled = ok;
        if (!ok) { lblStatus.Text = "Kein gueltiges Spielverzeichnis gewaehlt."; lblStatus.ForeColor = Color.Firebrick; }
        else if (running) { lblStatus.Text = "Das Spiel laeuft - zum Aendern bitte beenden."; lblStatus.ForeColor = Color.DarkOrange; }
        else if (installed) { lblStatus.Text = "Status: Aenderungen sind installiert."; lblStatus.ForeColor = Color.ForestGreen; }
        else { lblStatus.Text = "Status: Originalzustand (nichts installiert)."; lblStatus.ForeColor = SystemColors.ControlText; }
    }

    void Log(string s)
    {
        if (InvokeRequired) { BeginInvoke(new Action<string>(Log), s); return; }
        txtLog.AppendText(s + Environment.NewLine);
    }

    void Export()
    {
        using (var dlg = new FolderBrowserDialog())
        {
            dlg.Description = "Leeren Ordner fuer die Workshop-Dateien waehlen (der Spielordner bleibt unveraendert)";
            dlg.ShowNewFolderButton = true;
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            Run(true, dlg.SelectedPath);
        }
    }

    void Run(bool apply, string export = null)
    {
        string dir = Dir;
        var o = new ModOptions
        {
            Troops = chkTroops.Checked, Start = (int)numStart.Value, Max = (int)numMax.Value,
            Ai = chkAi.Checked, Forts = chkForts.Checked, Combos = chkCombos.Checked
        };
        busy = true;
        btnApply.Enabled = btnRemove.Enabled = btnBrowse.Enabled = btnExport.Enabled = false;
        UseWaitCursor = true;
        txtLog.Clear();
        lblStatus.Text = export != null ? "Wird exportiert..." : apply ? "Wird angewendet..." : "Wird entfernt...";
        lblStatus.ForeColor = SystemColors.ControlText;
        var th = new Thread(() =>
        {
            string err = null;
            try { if (apply) Patcher.Apply(dir, o, Log, export); else Patcher.Remove(dir, Log); }
            catch (UnauthorizedAccessException) { err = "Keine Schreibrechte im Spielordner. Bitte das Tool als Administrator starten."; }
            catch (Exception ex) { err = ex.Message; }
            BeginInvoke(new Action(() =>
            {
                busy = false; UseWaitCursor = false; btnBrowse.Enabled = true;
                if (err != null)
                {
                    Log("FEHLER: " + err);
                    err = err.Replace("im Spielordner", export != null ? "im gewaehlten Ordner" : "im Spielordner");
                    MessageBox.Show(this, err, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                UpdateStatus();
            }));
        });
        th.IsBackground = true;
        th.Start();
    }
}

// ---------- .big archives (BIGF/BIG4) ----------

static class BigArchive
{
    public class Entry { public string Name; public uint Offset, Size; }

    public static List<Entry> ReadIndex(string bigPath)
    {
        var list = new List<Entry>();
        using (var fs = File.OpenRead(bigPath))
        using (var br = new BinaryReader(fs))
        {
            if (fs.Length < 16) return list;
            string magic = Encoding.ASCII.GetString(br.ReadBytes(4));
            if (magic != "BIGF" && magic != "BIG4") return list;
            br.ReadUInt32();
            uint count = BE(br.ReadBytes(4));
            br.ReadBytes(4);
            var enc = Encoding.GetEncoding(28591);
            for (uint i = 0; i < count; i++)
            {
                var e = new Entry();
                e.Offset = BE(br.ReadBytes(4));
                e.Size = BE(br.ReadBytes(4));
                var name = new List<byte>(); byte c;
                while ((c = br.ReadByte()) != 0) name.Add(c);
                e.Name = enc.GetString(name.ToArray());
                list.Add(e);
            }
        }
        return list;
    }

    public static byte[] ReadEntry(string bigPath, Entry e)
    {
        using (var fs = File.OpenRead(bigPath))
        {
            fs.Position = e.Offset;
            var data = new byte[e.Size];
            int r = 0;
            while (r < data.Length) { int k = fs.Read(data, r, data.Length - r); if (k <= 0) break; r += k; }
            return RefPack.MaybeDecompress(data);
        }
    }

    public static byte[] ReadEntry(string bigPath, string entryName)
    {
        using (var fs = File.OpenRead(bigPath))
        using (var br = new BinaryReader(fs))
        {
            if (fs.Length < 16) return null;
            string magic = Encoding.ASCII.GetString(br.ReadBytes(4));
            if (magic != "BIGF" && magic != "BIG4") return null;
            br.ReadUInt32(); // archive size (LE)
            uint count = BE(br.ReadBytes(4));
            br.ReadBytes(4); // header size
            for (uint i = 0; i < count; i++)
            {
                uint off = BE(br.ReadBytes(4));
                uint size = BE(br.ReadBytes(4));
                var name = new List<byte>();
                byte c;
                while ((c = br.ReadByte()) != 0) name.Add(c);
                string n = Encoding.GetEncoding(28591).GetString(name.ToArray());
                if (string.Equals(n, entryName, StringComparison.OrdinalIgnoreCase))
                {
                    fs.Position = off;
                    byte[] data = br.ReadBytes((int)size);
                    return RefPack.MaybeDecompress(data);
                }
            }
        }
        return null;
    }

    public static void Write(string path, Dictionary<string, byte[]> files)
    {
        var enc = Encoding.GetEncoding(28591);
        var names = files.Keys.ToList();
        int headerSize = 16;
        foreach (var n in names) headerSize += 8 + enc.GetByteCount(n) + 1;
        headerSize += 8; // "L253" + padding like EA archives
        long total = headerSize + files.Values.Sum(v => (long)v.Length);

        string tmp = path + ".tmp";
        using (var fs = File.Create(tmp))
        using (var bw = new BinaryWriter(fs))
        {
            bw.Write(Encoding.ASCII.GetBytes("BIGF"));
            bw.Write((uint)total); // LE
            bw.Write(ToBE((uint)names.Count));
            bw.Write(ToBE((uint)headerSize));
            uint off = (uint)headerSize;
            foreach (var n in names)
            {
                bw.Write(ToBE(off));
                bw.Write(ToBE((uint)files[n].Length));
                bw.Write(enc.GetBytes(n));
                bw.Write((byte)0);
                off += (uint)files[n].Length;
            }
            bw.Write(Encoding.ASCII.GetBytes("L253"));
            bw.Write(new byte[4]);
            foreach (var n in names) bw.Write(files[n]);
        }
        try
        {
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }
        catch { try { File.Delete(tmp); } catch { } throw; }
    }

    static uint BE(byte[] b) { return (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]); }
    static byte[] ToBE(uint v) { return new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v }; }
}

// ---------- RefPack decompression (EA compression in .big files) ----------

static class RefPack
{
    public static byte[] MaybeDecompress(byte[] d)
    {
        int p = 0;
        if (d.Length >= 8 && d[0] == 'E' && d[1] == 'A' && d[2] == 'R' && d[3] == 0) p = 8;
        if (d.Length - p < 5 || d[p + 1] != 0xFB || (d[p] & 0x3E) != 0x10) return d;
        return Decompress(d, p);
    }

    static byte[] Decompress(byte[] d, int i)
    {
        byte flags = d[i]; i += 2;
        int size;
        if ((flags & 0x80) != 0) { size = d[i] << 24 | d[i + 1] << 16 | d[i + 2] << 8 | d[i + 3]; i += 4; if ((flags & 1) != 0) i += 4; }
        else { size = d[i] << 16 | d[i + 1] << 8 | d[i + 2]; i += 3; if ((flags & 1) != 0) i += 3; }
        var o = new byte[size]; int op = 0;
        while (i < d.Length)
        {
            int b0 = d[i], lit, len, off;
            if (b0 < 0x80)
            {
                int b1 = d[i + 1]; i += 2;
                lit = b0 & 3; len = ((b0 & 0x1C) >> 2) + 3; off = ((b0 & 0x60) << 3) + b1 + 1;
            }
            else if (b0 < 0xC0)
            {
                int b1 = d[i + 1], b2 = d[i + 2]; i += 3;
                lit = b1 >> 6; len = (b0 & 0x3F) + 4; off = ((b1 & 0x3F) << 8) + b2 + 1;
            }
            else if (b0 < 0xE0)
            {
                int b1 = d[i + 1], b2 = d[i + 2], b3 = d[i + 3]; i += 4;
                lit = b0 & 3; len = ((b0 & 0x0C) << 6) + b3 + 5; off = ((b0 & 0x10) << 12) + (b1 << 8) + b2 + 1;
            }
            else if (b0 < 0xFC)
            {
                i++; lit = ((b0 & 0x1F) << 2) + 4;
                Array.Copy(d, i, o, op, lit); i += lit; op += lit; continue;
            }
            else
            {
                i++; lit = b0 & 3;
                Array.Copy(d, i, o, op, lit); op += lit; break;
            }
            Array.Copy(d, i, o, op, lit); i += lit; op += lit;
            for (int k = 0; k < len; k++, op++) o[op] = o[op - off];
        }
        return o;
    }
}

// ---------- Map scripts (.map, format "CkMp") ----------
// Finds ScriptAction chunks "OVERRIDE_PLAYER_COMMAND_POINTS" (parameters: player, current CP, maximum CP)
// and raises the values for the human player (optionally for AI players too). Only changes numbers
// in place, file size and chunk structure stay identical.

static class MapPatcher
{
    const string ActionName = "OVERRIDE_PLAYER_COMMAND_POINTS";

    public static int Patch(byte[] d, int start, int max, bool includeAi, List<string> log)
    {
        if (d.Length < 8 || d[0] != 'C' || d[1] != 'k' || d[2] != 'M' || d[3] != 'p') return 0;
        int p0;
        var table = ReadTable(d, out p0);
        if (table == null) return 0;
        var rev = new Dictionary<string, uint>();
        foreach (var kv in table) if (!rev.ContainsKey(kv.Value)) rev[kv.Value] = kv.Key;
        uint oid;
        if (!rev.TryGetValue(ActionName, out oid)) return 0;

        var humans = HumanPlayers(d, p0, table, rev);
        var enc = Encoding.GetEncoding(28591);
        int count = 0;
        foreach (var chunkName in new[] { "ScriptAction", "ScriptActionFalse" })
        {
            uint cid;
            if (!rev.TryGetValue(chunkName, out cid)) continue;
            for (int p = p0; p + 22 < d.Length; p++)
            {
                if (U32(d, p) != cid) continue;
                int ver = d[p + 4] | d[p + 5] << 8;
                uint size = U32(d, p + 6);
                if (ver < 1 || ver > 5 || size < 20 || size > 5000 || p + 10 + size > d.Length) continue;
                int b = p + 10;
                if ((U32(d, b + 4) >> 8) != oid) continue;
                if (U32(d, b + 8) != 3) continue;          // 3 parameters
                int q = b + 12;
                // Parameter 1: player (type, int, real, string)
                int len = d[q + 12] | d[q + 13] << 8;
                if (q + 14 + len > b + size) continue;
                string player = enc.GetString(d, q + 14, len);
                q += 14 + len;
                // Parameter 2: current CP (int)
                if (U32(d, q) != 0) continue;
                int posStart = q + 4;
                len = d[q + 12] | d[q + 13] << 8; q += 14 + len;
                // Parameter 3: maximum CP (int)
                if (U32(d, q) != 0) continue;
                int posMax = q + 4;

                // "<Local Player>" = the human player (e.g. Lorien, Fornost, Mirkwood)
                bool isHuman = humans.Contains(player) || player == "<Local Player>";
                if (!isHuman && !includeAi) continue;
                int oldS = (int)U32(d, posStart), oldM = (int)U32(d, posMax);
                int ns = Math.Max(oldS, start), nm = Math.Max(oldM, max);
                if (ns > nm) ns = nm;
                if (ns == oldS && nm == oldM) continue;
                W32(d, posStart, (uint)ns); W32(d, posMax, (uint)nm);
                log.Add(player + " " + oldS + "/" + oldM + " -> " + ns + "/" + nm);
                count++;
            }
        }
        return count;
    }

    static Dictionary<uint, string> ReadTable(byte[] d, out int end)
    {
        end = 0;
        var t = new Dictionary<uint, string>();
        int cnt = (int)U32(d, 4), p = 8;
        if (cnt < 0 || cnt > 100000) return null;
        for (int i = 0; i < cnt; i++)
        {
            int l = d[p];
            string s = Encoding.ASCII.GetString(d, p + 1, l);
            t[U32(d, p + 1 + l)] = s;
            p += 1 + l + 4;
        }
        end = p;
        return t;
    }

    // Player dicts in the SidesList: entry "playerName" (string) + "playerIsHuman" (bool) in the same dict.
    static HashSet<string> HumanPlayers(byte[] d, int p0, Dictionary<uint, string> t, Dictionary<string, uint> rev)
    {
        var res = new HashSet<string>();
        uint kn, kh;
        if (!rev.TryGetValue("playerName", out kn) || !rev.TryGetValue("playerIsHuman", out kh)) return res;
        uint pat = (kn << 8) | 3;
        var enc = Encoding.GetEncoding(28591);
        for (int p = p0; p + 6 < d.Length; p++)
        {
            if (U32(d, p) != pat) continue;
            int l = d[p + 4] | d[p + 5] << 8;
            if (l == 0 || l > 64 || p + 6 + l > d.Length) continue;
            string name = enc.GetString(d, p + 6, l);
            for (int back = 2; back < 600 && p - back >= p0; back++)
            {
                int s = p - back;
                int cnt = d[s] | d[s + 1] << 8;
                if (cnt < 1 || cnt > 60) continue;
                int q = s + 2; bool ok = true, found = false; int human = -1;
                for (int i = 0; i < cnt && ok; i++)
                {
                    if (q + 4 > d.Length) { ok = false; break; }
                    uint kt = U32(d, q); int ty = (int)(kt & 0xff); uint k = kt >> 8;
                    if (!t.ContainsKey(k) || ty > 4) { ok = false; break; }
                    if (q == p) found = true;
                    q += 4;
                    if (q + 2 > d.Length) { ok = false; break; }
                    if (ty == 0) { if (k == kh) human = d[q]; q += 1; }
                    else if (ty == 1 || ty == 2) q += 4;
                    else if (ty == 3) q += 2 + (d[q] | d[q + 1] << 8);
                    else q += 2 + 2 * (d[q] | d[q + 1] << 8);
                }
                if (ok && found) { if (human == 1) res.Add(name); break; }
            }
        }
        return res;
    }

    static uint U32(byte[] d, int p) { return (uint)(d[p] | d[p + 1] << 8 | d[p + 2] << 16 | d[p + 3] << 24); }
    static void W32(byte[] d, int p, uint v) { d[p] = (byte)v; d[p + 1] = (byte)(v >> 8); d[p + 2] = (byte)(v >> 16); d[p + 3] = (byte)(v >> 24); }
}

// ---------- Combined factions for skirmish ----------
// Creates additional PlayerTemplates (e.g. "Mordor + Goblins"): fortress + spellbook + AI of the first faction,
// builders and heroes of both factions. The fortress hero menus are extended to up to 11 slots
// (like the campaign does itself for Rivendell). The regular factions stay unchanged.

static class FactionCombiner
{
    public const string StrPath = "data\\lotr.str";
    static Action<string> Log = s => { };
    const string PtPath = "data\\ini\\playertemplate.ini";
    const string CsPath = "data\\ini\\commandset.ini";
    static readonly Encoding L1 = Encoding.GetEncoding(28591);

    static readonly string[][] ClassicCombos = {
        new[] { "FactionMordor",   "FactionWild" },
        new[] { "FactionMordor",   "FactionIsengard" },
        new[] { "FactionIsengard", "FactionWild" },
        new[] { "FactionMen",      "FactionElves" },
        new[] { "FactionMen",      "FactionDwarves" },
        new[] { "FactionElves",    "FactionDwarves" },
    };
    // Fun variant for Army 2: one builder of every faction
    public const string AllMarker = "*ALLE*";
    public static readonly string[] BaseFactions = { "FactionMen", "FactionElves", "FactionDwarves", "FactionIsengard", "FactionMordor", "FactionWild" };

    // Result for the game.dat patch: order of all PlayerTemplates (= index in the game)
    // and the pairs (first faction, second faction, combined faction).
    public static List<string> TemplateOrder = new List<string>();
    public static List<string[]> Pairs = new List<string[]>();
    static readonly Dictionary<string, string> FortressSet = new Dictionary<string, string> {
        { "FactionMen", "MenFortressCommandSet" }, { "FactionElves", "ElvenFortressCommandSet" },
        { "FactionDwarves", "DwarvenFortressCommandSet" }, { "FactionIsengard", "IsengardFortressCommandSet" },
        { "FactionMordor", "MordorFortressCommandSet" }, { "FactionWild", "WildFortressCommandSet" } };

    // Returns: additional language archives (path -> lotr.str content)
    public static Dictionary<string, byte[]> Build(string dir,
        Dictionary<string, KeyValuePair<string, BigArchive.Entry>> idx, Dictionary<string, byte[]> outFiles, Action<string> log, bool armee2)
    {
        Log = log ?? (s => { });
        TemplateOrder = new List<string>(); Pairs = new List<string[]>();
        // Army 2 mode: all ordered pairs (first faction provides fortress/heroes/AI), hidden from the army list.
        // Otherwise: the 6 classic combos as separate entries in the army list.
        var combos = armee2
            ? BaseFactions.SelectMany(x => BaseFactions.Where(y => y != x).Select(y => new[] { x, y })
                  .Concat(new[] { new[] { x, AllMarker } })).ToArray()
            : ClassicCombos;
        var langOut = new Dictionary<string, byte[]>();
        string pt = Load(idx, outFiles, PtPath), cs = Load(idx, outFiles, CsPath);
        if (pt == null || cs == null) { Log("  playertemplate.ini/commandset.ini nicht gefunden - uebersprungen."); return langOut; }

        // 1) Extend the fortress hero menus
        var slots = new Dictionary<string, int>();
        foreach (var kv in FortressSet)
        {
            int n;
            cs = ExtendHeroMenu(cs, kv.Value, out n);
            slots[kv.Key] = n;
        }

        // 2) Names from the language file
        string langPrefix; string strFileBig;
        byte[] str = FindStr(dir, out langPrefix, out strFileBig);

        var nameDefs = new List<string[]>();   // id, faction 1, faction 2 (or AllMarker), side
        var sbPt = new StringBuilder();
        var sideMap = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var comboArmies = new List<string[]>();   // combined faction, side of faction 1, sides of the other factions
        foreach (var c in combos)
        {
            bool all = c[1] == AllMarker;
            var secNames = all ? BaseFactions.Where(f => f != c[0]).ToArray() : new[] { c[1] };
            string a = Block(pt, c[0]);
            var bs = secNames.Select(x => Block(pt, x)).ToList();
            if (a == null || bs.Any(x => x == null)) continue;
            string b = bs[0];
            string id = c[0] + (all ? "All" : c[1].Substring("Faction".Length));
            if (Block(pt, id) != null) continue;

            string porterA = Porter(a);
            var heroes = new List<string> { "CreateAHero" };
            foreach (var h in new[] { a }.Concat(bs).SelectMany(x => List(x, "BuildableHeroesMP")))
                if (h != "CreateAHero" && !heroes.Contains(h)) heroes.Add(h);
            int cap = slots.ContainsKey(c[0]) ? slots[c[0]] : 7;
            var dropped = heroes.Skip(cap + 1).ToList();
            heroes = heroes.Take(cap + 1).ToList();

            string t = a;
            t = Regex.Replace(t, @"^[ \t]*;?[ \t]*StartingUnit(Offset)?\d[ \t]*=[^\r\n]*\r?\n", "", RegexOptions.Multiline);
            t = SetKey(t, "BuildableHeroesMP", string.Join(" ", heroes));
            t = SetKey(t, "InitialUpgrades", string.Join(" ", new[] { a }.Concat(bs).SelectMany(x => List(x, "InitialUpgrades")).Distinct()));
            t = SetKey(t, "IntrinsicSciencesMP", string.Join(" ", new[] { a }.Concat(bs).SelectMany(x => List(x, "IntrinsicSciencesMP")).Distinct()));
            t = SetKey(t, "DisplayName", "INI:" + id);
            // Army 2 mode: keep the side of the first faction. Objects (units, buildings, builders) carry a side,
            // and the skirmish AI only uses objects of its own side - with an own side a bot stays idle.
            // Templates sharing a side are not registered as playable by the game (so they also stay out of
            // the army list); the start hook therefore writes the template into the slot directly.
            // Legacy mode (visible combos): own side, because the army list needs a registered side.
            string primSide = List(a, "Side").FirstOrDefault();
            string newSide = armee2 && primSide != null ? primSide : id.Substring("Faction".Length);
            if (!armee2) t = SetKey(t, "Side", newSide);
            if (!armee2 && primSide != null)
            {
                if (!sideMap.ContainsKey(primSide)) sideMap[primSide] = new List<string>();
                sideMap[primSide].Add(newSide);
            }
            // Pair: 2 + 2 builders; "All": one of every faction
            var porters = all ? new[] { porterA }.Concat(bs.Select(Porter)).ToList()
                              : new List<string> { porterA, porterA, Porter(b), Porter(b) };
            int[][] pos = { new[] { 1, 240 }, new[] { 1, 190 }, new[] { 80, 240 }, new[] { 80, 190 }, new[] { 160, 240 }, new[] { 160, 190 } };
            string units = "";
            for (int k = 0; k < porters.Count && k < pos.Length; k++)
                units += "\tStartingUnit" + k + " = " + porters[k] + "\r\n\tStartingUnitOffset" + k + " = X:" + pos[k][0] + " Y:" + pos[k][1] + " Z:0\r\n";
            t = Regex.Replace(t, @"^(PlayerTemplate[ \t]+)" + c[0] + @"\b([^\r\n]*\r?\n)", m => m.Groups[1].Value + id + m.Groups[2].Value + units, RegexOptions.Multiline);
            sbPt.Append("\r\n; Kombiniertes Volk (Mixed Army tool)\r\n").Append(t).Append("\r\n");

            string nameA = StrValue(str, "INI:" + c[0]) ?? c[0].Substring(7);
            string nameB = all ? "alle V\u00f6lker" : StrValue(str, "INI:" + c[1]) ?? c[1].Substring(7);
            nameDefs.Add(new[] { id, c[0], c[1], newSide });
            if (armee2 && primSide != null && bs.All(x => List(x, "Side").Any()))
                comboArmies.Add(new[] { id, primSide }.Concat(bs.Select(x => List(x, "Side").First())).ToArray());
            Pairs.Add(new[] { c[0], c[1], id });
            if (!armee2 || c[1] == BaseFactions.First(f => f != c[0]))
                Log("  " + (armee2 ? StrValue(str, "INI:" + c[0]) + " + ...: " : nameA + " + " + nameB + ": ") + (heroes.Count - 1) + " Helden"
                    + (dropped.Count > 0 ? " (kein Platz fuer: " + string.Join(", ", dropped) + ")" : ""));
        }
        if (sbPt.Length == 0) { Log("  Nichts zu tun."); return langOut; }

        outFiles[CsPath] = L1.GetBytes(cs);
        outFiles[PtPath] = L1.GetBytes(pt + "\r\n" + sbPt);
        foreach (Match m in Regex.Matches(pt + "\r\n" + sbPt, @"^[ \t]*PlayerTemplate[ \t]+(\w+)", RegexOptions.Multiline))
            if (!TemplateOrder.Contains(m.Groups[1].Value, StringComparer.OrdinalIgnoreCase)) TemplateOrder.Add(m.Groups[1].Value);
        if (armee2) Log("  " + Pairs.Count + " Kombinationen angelegt.");
        PropagateSides(idx, outFiles, sideMap);
        if (armee2) AddComboArmies(idx, outFiles, comboArmies);
        if (armee2) AddComboBases(idx, outFiles, comboArmies);

        // One language file per language that has a lotr.str (the patch ships all languages).
        // The game only loads "lang\<game language>*.big", the other files do no harm.
        var langs = FindAllStr(dir);
        foreach (var lg in langs)
        {
            bool de = lg.Key.Equals("German", StringComparison.OrdinalIgnoreCase);
            string st = L1.GetString(lg.Value);
            if (armee2)
            {
                st = SetStr(st, "APT:HdrHandicap", de ? "Armee 2" : "Army 2");
                st = SetStr(st, "TOOLTIP:Skirmish/tooltipHandicap", de
                    ? "Zweite Armee: bringt zwei eigene Bauherren mit (\"Alle V\u00f6lker\": je einen von jedem Volk). Festung, Helden und Zauberbuch kommen von der ersten Armee."
                    : "Second army: adds two of its builders (\"All factions\": one builder of every faction). Fortress, heroes and spellbook come from the first army.");
                st = SetStr(st, "APT:KPArmee2None", de ? "Keine" : "None");
                st = SetStr(st, "APT:KPArmee2All", de ? "Alle V\u00f6lker" : "All factions");
            }
            var sb = new StringBuilder();
            foreach (var nd in nameDefs)
            {
                string a = StrValue(lg.Value, "INI:" + nd[1]) ?? nd[1].Substring(7);
                string b = nd[2] == AllMarker ? (de ? "alle V\u00f6lker" : "all factions") : StrValue(lg.Value, "INI:" + nd[2]) ?? nd[2].Substring(7);
                sb.Append("\r\nINI:" + nd[0] + "\r\n\"" + a + " + " + b + "\"\r\nEND\r\n");
                // Without a "SIDE:" string the faction does not show up in the army list (only reachable via Army 2).
                if (!armee2) sb.Append("\r\nSIDE:" + nd[3] + "\r\n\"" + a + " + " + b + "\"\r\nEND\r\n");
            }
            langOut[Path.Combine(dir, "lang", lg.Key + Program.LangModSuffix)] = L1.GetBytes(st + sb.ToString());
        }
        if (langs.Count > 0) Log("  Namen eingetragen (" + langs.Count + " Sprachen: " + string.Join(", ", langs.Keys) + ").");
        else Log("  Hinweis: keine lotr.str gefunden - die Namen erscheinen evtl. als 'MISSING'.");
        return langOut;
    }

    // Copy everything that depends on the side name from the first faction to the new sides:
    //  - CastleToUnpackForFaction (castles/camps on fortress maps)
    //  - UsableFactions (Create-a-Hero)
    //  - Skirmish AI blocks keyed by side: AIBase (base build plans), AIDozerAssignment (which unit builds)
    //    and ArmyDefinition (production/army AI - without it a bot with that side does nothing)
    static void PropagateSides(Dictionary<string, KeyValuePair<string, BigArchive.Entry>> idx,
        Dictionary<string, byte[]> outFiles, Dictionary<string, List<string>> sideMap)
    {
        if (sideMap.Count == 0) return;
        var rxCastle = new Regex(@"^([ \t]*CastleToUnpackForFaction[ \t]*=[ \t]*)(\w+)([^\r\n]*)(\r?\n)", RegexOptions.Multiline);
        var rxUsable = new Regex(@"^([ \t]*UsableFactions[ \t]*=)([^;/\r\n]*)", RegexOptions.Multiline);
        // top-level blocks only: their "End" is at column 0, nested sub-blocks are indented
        var rxAiBase = new Regex(@"^(AIBase|AIDozerAssignment|ArmyDefinition)[ \t]+(\S+).*?^End[^\r\n]*", RegexOptions.Multiline | RegexOptions.Singleline);
        int castles = 0, usable = 0, aibases = 0, armies = 0, dozers = 0, files = 0;
        foreach (var path in idx.Keys.Where(k => k.StartsWith(@"data\ini\", StringComparison.OrdinalIgnoreCase)
                     && (k.EndsWith(".ini", StringComparison.OrdinalIgnoreCase) || k.EndsWith(".inc", StringComparison.OrdinalIgnoreCase))).ToList())
        {
            string text = Load(idx, outFiles, path);
            if (text == null) continue;
            bool hasC = text.IndexOf("CastleToUnpackForFaction", StringComparison.OrdinalIgnoreCase) >= 0;
            // UsableFactions is a fixed enum in game.dat - new sides are invalid there (crash).
            bool hasU = false;
            bool hasA = text.IndexOf("AIBase", StringComparison.Ordinal) >= 0
                     || text.IndexOf("AIDozerAssignment", StringComparison.Ordinal) >= 0
                     || text.IndexOf("ArmyDefinition", StringComparison.Ordinal) >= 0;
            if (!hasC && !hasU && !hasA) continue;
            string orig = text;
            if (hasC)
                text = rxCastle.Replace(text, m =>
                {
                    List<string> ns;
                    if (!sideMap.TryGetValue(m.Groups[2].Value, out ns)) return m.Value;
                    var sb = new StringBuilder(m.Value);
                    foreach (var s in ns) { sb.Append(m.Groups[1].Value + s + m.Groups[3].Value + m.Groups[4].Value); castles++; }
                    return sb.ToString();
                });
            if (hasU)
                text = rxUsable.Replace(text, m =>
                {
                    var toks = m.Groups[2].Value.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).ToList();
                    var add = toks.Where(x => sideMap.ContainsKey(x)).SelectMany(x => sideMap[x]).Where(x => !toks.Contains(x)).ToList();
                    if (add.Count == 0) return m.Value;
                    usable++;
                    return m.Groups[1].Value + " " + string.Join(" ", toks.Concat(add)) + " ";
                });
            if (hasA)
            {
                var extra = new StringBuilder();
                foreach (Match m in rxAiBase.Matches(text))
                {
                    var sm = Regex.Match(m.Value, @"^[ \t]*Side[ \t]*=[ \t]*(\w+)", RegexOptions.Multiline);
                    List<string> ns;
                    if (!sm.Success || !sideMap.TryGetValue(sm.Groups[1].Value, out ns)) continue;
                    foreach (var s in ns)
                    {
                        string blk = Regex.Replace(m.Value, @"^([ \t]*Side[ \t]*=[ \t]*)\w+", "${1}" + s, RegexOptions.Multiline);
                        // AIBase names repeat in the original, the other two get a unique name to be safe
                        if (m.Groups[1].Value != "AIBase")
                            blk = m.Groups[1].Value + " " + m.Groups[2].Value + "_" + s + blk.Substring(m.Groups[1].Length + 1 + m.Groups[2].Length);
                        extra.Append("\r\n").Append(blk).Append("\r\n");
                        if (m.Groups[1].Value == "AIBase") aibases++; else if (m.Groups[1].Value == "ArmyDefinition") armies++; else dozers++;
                    }
                }
                if (extra.Length > 0) text += "\r\n; Kombinierte Voelker (Mixed Army tool)" + extra;
            }
            if (!ReferenceEquals(text, orig) && text != orig) { outFiles[path] = L1.GetBytes(text); files++; }
        }
        Log("  Side-Daten uebernommen: " + castles + " Burg-Eintraege, "
            + aibases + " KI-Basen, " + armies + " KI-Armeen, " + dozers + " KI-Bauherren (" + files + " Dateien).");
    }

    // Skirmish AI army per combined faction. Every AI player gets the ArmyDefinition of its side
    // (ArmyDefinition = map keyed by side; it holds exactly one AIEconomyAssigment, a later one overwrites).
    // Each combination gets a copy of the first faction's ArmyDefinition with "Side = <combined faction>" and
    // the economy building of the second faction; the game.dat hook (GameDatPatcher, CAVE_ARMY) looks up the
    // ArmyDefinition by the name of the player's template first, so a bot builds the second faction's economy
    // building with that faction's builders. Normal factions have no such entry and are unchanged.
    // The army also gets the units of the other factions (ArmyMemberDefinition blocks); the army percentages are
    // divided by the number of factions, so the bot recruits from the buildings of all of them. An "all factions"
    // combination gets the economy building of the next faction (one economy building per army).
    // OffensiveBuildings (StructureCreep) lists the other factions' buildings too, without the first faction's
    // fortress, so a further fortress is built by another faction's builder (game.dat hook CAVE_DOZER).
    const string AiDataPath = @"data\ini\default\skirmishaidata.ini";
    static void AddComboArmies(Dictionary<string, KeyValuePair<string, BigArchive.Entry>> idx, Dictionary<string, byte[]> outFiles, List<string[]> combos)
    {
        string text = Load(idx, outFiles, AiDataPath);
        if (text == null || combos.Count == 0) return;
        var rxSide = new Regex(@"^([ \t]*Side[ \t]*=[ \t]*)(\w+)", RegexOptions.Multiline);
        var rxEco = new Regex(@"^[ \t]+AIEconomyAssigment[ \t]+\S+.*?^[ \t]+End[^\r\n]*\r?\n", RegexOptions.Multiline | RegexOptions.Singleline);
        var armyBySide = new Dictionary<string, Match>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in Regex.Matches(text, @"^ArmyDefinition[ \t]+(\S+).*?^End[^\r\n]*", RegexOptions.Multiline | RegexOptions.Singleline))
        {
            var sd = rxSide.Match(m.Value);
            if (sd.Success && !armyBySide.ContainsKey(sd.Groups[2].Value)) armyBySide[sd.Groups[2].Value] = m;   // the game keeps the first one
        }
        var sb = new StringBuilder("\r\n; Army 2: skirmish AI army per combined faction (Mixed Army tool)\r\n");
        int count = 0;
        var rxMember = new Regex(@"^[ \t]+ArmyMemberDefinition[ \t]+\S+.*?^[ \t]+End[^\r\n]*\r?\n", RegexOptions.Multiline | RegexOptions.Singleline);
        var rxPct = new Regex(@"^([ \t]*PercentageOfArmyPhase\d[ \t]*=[ \t]*)([0-9.]+)", RegexOptions.Multiline);
        var rxOff = new Regex(@"^[ \t]*OffensiveBuildings[ \t]*=([^;\r\n]*)", RegexOptions.Multiline);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        foreach (var c in combos)
        {
            Match a; var others = new List<Match>();
            if (!armyBySide.TryGetValue(c[1], out a)) continue;
            foreach (var side in c.Skip(2)) { Match o; if (armyBySide.TryGetValue(side, out o)) others.Add(o); }
            if (others.Count != c.Length - 2 || others.Count == 0) continue;
            var ea = rxEco.Match(a.Value); var eb = rxEco.Match(others[0].Value);
            if (!ea.Success || !eb.Success) continue;
            int parts = others.Count + 1;
            Func<string, string> share = blk => rxPct.Replace(blk, m => m.Groups[1].Value
                + (double.Parse(m.Groups[2].Value, inv) / parts).ToString("0.0##", inv));
            var more = new StringBuilder();
            for (int o = 0; o < others.Count; o++)
                foreach (Match m in rxMember.Matches(others[o].Value))
                    more.Append(share(Regex.Replace(m.Value, @"(ArmyMemberDefinition[ \t]+)(\S+)", x => x.Groups[1].Value + x.Groups[2].Value + "_KP" + (o + 2))));
            string rest = rxMember.Replace(a.Value.Substring(ea.Index + ea.Length), m => share(m.Value));
            var members = rxMember.Matches(rest);
            int insertAt = members.Count > 0 ? members[members.Count - 1].Index + members[members.Count - 1].Length : 0;
            rest = rest.Substring(0, insertAt) + "\r\n" + more + rest.Substring(insertAt);
            string army = a.Value.Substring(0, ea.Index) + eb.Value + rest;
            string offMore = string.Join(" ", others.Select(o => rxOff.Match(o.Value)).Where(m => m.Success).Select(m => m.Groups[1].Value.Trim()));
            // The bot already starts with the first faction's fortress: leave it out when another faction brings
            // one, so a further fortress (StructureCreep picks from this list) is another faction's.
            if (offMore.Length > 0)
                army = Regex.Replace(army, @"^([ \t]*OffensiveBuildings[ \t]*=)([^;\r\n]*?)[ \t]*(;[^\r\n]*)?(?=\r?$)", m =>
                {
                    var own = m.Groups[2].Value.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).ToList();
                    if (offMore.IndexOf("Fortress", StringComparison.OrdinalIgnoreCase) >= 0)
                        own.RemoveAll(x => x.IndexOf("Fortress", StringComparison.OrdinalIgnoreCase) >= 0);
                    return m.Groups[1].Value + " " + string.Join(" ", own.Concat(new[] { offMore })) + (m.Groups[3].Success ? " " + m.Groups[3].Value : "");
                }, RegexOptions.Multiline);
            army = Regex.Replace(army, @"^(ArmyDefinition[ \t]+)(\S+)", m => m.Groups[1].Value + m.Groups[2].Value + "_" + c[0]);
            army = rxSide.Replace(army, m => m.Groups[1].Value + c[0], 1);
            sb.Append(army).Append("\r\n\r\n");
            count++;
        }
        if (count == 0) return;
        outFiles[AiDataPath] = L1.GetBytes(text + sb);
        Log("  KI: " + count + " Kombi-Armeen (Einheiten aller Voelker, Wirtschaftsgebaeude des zweiten Volks).");
    }

    // Skirmish AI base plans per combined faction. AIBase entries are a map keyed by side -> list of base maps
    // (bases\<map>\<map>.bse); the game.dat hook (CAVE_BASE) looks up the list by the template name first, and
    // the game picks one of the listed plans at random. Every combination gets mixed copies of the first
    // faction's skirmish bases (several variants per base, different seeds). In a copy every production building
    // and tower is the building of the same role of one of the combined factions. The production buildings the
    // bot builds first (lowest phase, highest priority) go to one faction each, in an order that rotates with the
    // variant (pair: variant 1 first faction first, variant 2 second faction first); all other production
    // buildings and towers are a coin flip between the factions. The game.dat hook CAVE_DOZER lets the matching
    // builder build them.
    static readonly Dictionary<string, string[]> Producers = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase) {
        { "Men", new[] { "GondorBarracks", "GondorArcherRange", "GondorStable" } },
        { "Elves", new[] { "ElvenBarracks", "ElvenGreenPasture", "ElvenEntMoot" } },
        { "Dwarves", new[] { "DwarfBarracks", "DwarvenArcheryRange", "DwarvenSiegeWorks" } },
        { "Isengard", new[] { "IsengardUrukPit", "IsengardWargPit", "IsengardSiegeWorks" } },
        { "Mordor", new[] { "MordorOrcPit", "MordorTrollCage", "MordorHaradrimPalace" } },
        { "Wild", new[] { "GoblinCave", "WildSpiderPit", "GoblinFissure" } } };
    static readonly Dictionary<string, string> Towers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
        { "Men", "GondorBattleTower" }, { "Elves", "ElvenBattleTower" }, { "Dwarves", "DwarvenSentryTower" },
        { "Isengard", "IsengardBattleTower" }, { "Mordor", "MordorBattleTower" }, { "Wild", "WildSentryTower" } };
    const int BaseVariantsPair = 2, BaseVariantsAll = 4;

    static void AddComboBases(Dictionary<string, KeyValuePair<string, BigArchive.Entry>> idx, Dictionary<string, byte[]> outFiles, List<string[]> combos)
    {
        string text = Load(idx, outFiles, AiDataPath);
        if (text == null) return;
        var basesBySide = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in Regex.Matches(text, @"^AIBase[ \t]+\S+(.*?)^End", RegexOptions.Multiline | RegexOptions.Singleline))
        {
            var sd = Regex.Match(m.Groups[1].Value, @"^[ \t]*Side[ \t]*=[ \t]*(\w+)", RegexOptions.Multiline);
            var mp = Regex.Match(m.Groups[1].Value, @"^[ \t]*Map[ \t]*=[ \t]*""([^""]+)""", RegexOptions.Multiline);
            if (!sd.Success || !mp.Success || !m.Groups[1].Value.Contains("\"<ANY>\"")) continue;
            if (!basesBySide.ContainsKey(sd.Groups[1].Value)) basesBySide[sd.Groups[1].Value] = new List<string>();
            if (!basesBySide[sd.Groups[1].Value].Contains(mp.Groups[1].Value)) basesBySide[sd.Groups[1].Value].Add(mp.Groups[1].Value);
        }
        var sb = new StringBuilder("\r\n; Army 2: AI base plans per combined faction (Mixed Army tool)\r\n");
        int files = 0, swapped = 0, total = 0;
        foreach (var c in combos)
        {
            List<string> maps;
            var sides = c.Skip(1).ToList();
            if (sides.Count < 2 || !basesBySide.TryGetValue(sides[0], out maps) || sides.Any(x => !Producers.ContainsKey(x) || !Towers.ContainsKey(x))) continue;
            var prodOf = sides.Select(x => Producers[x]).ToList(); var towerOf = sides.Select(x => Towers[x]).ToList();
            int nf = sides.Count, variants = nf == 2 ? BaseVariantsPair : BaseVariantsAll;
            int k = 0, mi = 0;
            foreach (var map in maps)
            {
                mi++;
                string src = @"bases\" + map.ToLowerInvariant() + @"\" + map.ToLowerInvariant() + ".bse";
                KeyValuePair<string, BigArchive.Entry> e;
                if (!idx.TryGetValue(src, out e)) continue;
                byte[] orig = BigArchive.ReadEntry(e.Key, e.Value);
                for (int v = 0; v < variants; v++)
                {
                    string name = "KP " + c[0] + " " + (k + 1);
                    int seed = 17, n = 0, all = 0;
                    foreach (char ch in c[0] + "|" + map + "|" + v) seed = unchecked(seed * 31 + ch);
                    var rnd = new Random(seed);
                    var list = ReadCastleTemplates(orig);
                    if (list == null) continue;
                    var newName = new string[list.Count];
                    Func<string, int> roleOf = t => Array.FindIndex(prodOf[0], x => string.Equals(x, t, StringComparison.OrdinalIgnoreCase));
                    var prod = Enumerable.Range(0, list.Count).Where(i => roleOf(list[i].Item1) >= 0)
                        .OrderBy(i => list[i].Item3).ThenByDescending(i => list[i].Item2).ThenBy(i => i).ToList();
                    int rot = (v + (mi - 1) * variants) % nf;
                    for (int i = 0; i < list.Count; i++)
                    {
                        int role = roleOf(list[i].Item1);
                        bool tower = string.Equals(list[i].Item1, towerOf[0], StringComparison.OrdinalIgnoreCase);
                        if (role < 0 && !tower) continue;
                        all++;
                        int rank = role >= 0 ? prod.IndexOf(i) : -1;
                        int f = rank >= 0 && rank < nf ? (rank + rot) % nf : rnd.Next(nf);
                        if (f == 0) continue;
                        newName[i] = role >= 0 ? prodOf[f][role] : towerOf[f]; n++;
                    }
                    int at = 0;
                    byte[] mapped = RenameObjects(orig, tmpl => newName[at++], name);
                    if (mapped == null || n == 0) continue;
                    k++;
                    outFiles[@"bases\" + name.ToLowerInvariant() + @"\" + name.ToLowerInvariant() + ".bse"] = mapped;
                    sb.Append("AIBase KPBase_" + c[0] + "_" + k + "\r\n\tSide = " + c[0] + "\r\n\tMap = \"" + name + "\"\r\n\tGameMapToUseOn = \"<ANY>\"\r\nEnd\r\n\r\n");
                    files++; swapped += n; total += all;
                }
            }
        }
        if (files == 0) return;
        outFiles[AiDataPath] = L1.GetBytes(text + sb);
        Log("  KI: " + files + " gemischte Basis-Plaene (" + swapped + " von " + total + " Kasernen/Tuermen von anderen Voelkern).");
    }

    // Build list of a base map file: (template, priority, phase) per CastleTemplates entry in file order.
    static List<Tuple<string, uint, uint>> ReadCastleTemplates(byte[] d)
    {
        if (d.Length < 8 || d[0] != 'C' || d[1] != 'k' || d[2] != 'M' || d[3] != 'p') return null;
        int n = BitConverter.ToInt32(d, 4), p = 8; uint castle = 0xffffffff;
        for (int i = 0; i < n; i++)
        {
            int l = d[p];
            if (Encoding.ASCII.GetString(d, p + 1, l) == "CastleTemplates") castle = BitConverter.ToUInt32(d, p + 1 + l);
            p += 1 + l + 4;
        }
        for (; p + 10 <= d.Length; p += 10 + BitConverter.ToInt32(d, p + 6))
        {
            if (BitConverter.ToUInt32(d, p) != castle) continue;
            int q = p + 14, cnt = BitConverter.ToInt32(d, q); q += 4;
            var list = new List<Tuple<string, uint, uint>>();
            for (int i = 0; i < cnt; i++)
            {
                q += 2 + BitConverter.ToUInt16(d, q);
                int l = BitConverter.ToUInt16(d, q); string tmpl = Encoding.ASCII.GetString(d, q + 2, l);
                q += 2 + l + 16;
                list.Add(Tuple.Create(tmpl, BitConverter.ToUInt32(d, q), BitConverter.ToUInt32(d, q + 4)));
                q += 8;
            }
            return list;
        }
        return null;
    }

    // Rewrite the template names in a base map file (CkMp chunk format). The AI build list is the chunk
    // CastleTemplates (int, int count, per entry: string, string template, x, y, z, angle, priority, phase, then
    // 4 trailing bytes); ObjectsList (Object: x, y, z, angle, flags, template, properties) is the editor view and
    // gets the same names. rename is called once per build list entry; objects follow in the same order.
    // rename returns null to keep a name. Strings are ushort length + ASCII.
    // The CastleTemplates chunk starts with the id of a name in the file's name table: the game attaches the
    // build list to the AIBase whose Map has that name, so it is set to baseName (the new AIBase map name).
    // The terrain chunks (HeightMapData, BlendTileData, ~1.2 MB) are left out: the game only reads
    // CastleTemplates from base files (AIBaseStore reset 0x81f095, castle loader 0x72f8xx).
    static byte[] RenameObjects(byte[] d, Func<string, string> rename, string baseName)
    {
        if (d.Length < 8 || d[0] != 'C' || d[1] != 'k' || d[2] != 'M' || d[3] != 'p') return null;
        int n = BitConverter.ToInt32(d, 4), p = 8; uint objList = 0xffffffff, castle = 0xffffffff, heightMap = 0xffffffff, blendTiles = 0xffffffff;
        var table = new List<KeyValuePair<string, uint>>();
        for (int i = 0; i < n; i++)
        {
            int l = d[p]; string nm = Encoding.ASCII.GetString(d, p + 1, l); uint id = BitConverter.ToUInt32(d, p + 1 + l);
            table.Add(new KeyValuePair<string, uint>(nm, id));
            if (nm == "ObjectsList") objList = id;
            if (nm == "CastleTemplates") castle = id;
            if (nm == "HeightMapData") heightMap = id;
            if (nm == "BlendTileData") blendTiles = id;
            p += 1 + l + 4;
        }
        // first pass: decide the new names in build list order
        var queue = new Dictionary<string, Queue<string>>(StringComparer.OrdinalIgnoreCase);
        uint castleNameId = 0xffffffff;
        for (int q0 = p; q0 + 10 <= d.Length; )
        {
            uint cid = BitConverter.ToUInt32(d, q0); int size = BitConverter.ToInt32(d, q0 + 6);
            if (cid == castle)
            {
                castleNameId = BitConverter.ToUInt32(d, q0 + 10) >> 8;
                int q = q0 + 10 + 4, cnt = BitConverter.ToInt32(d, q); q += 4;
                for (int i = 0; i < cnt; i++)
                {
                    q += 2 + BitConverter.ToUInt16(d, q);
                    int l = BitConverter.ToUInt16(d, q); string tmpl = Encoding.ASCII.GetString(d, q + 2, l);
                    string nw = rename(tmpl) ?? tmpl;
                    if (!queue.ContainsKey(tmpl)) queue[tmpl] = new Queue<string>();
                    queue[tmpl].Enqueue(nw);
                    q += 2 + l + 24;
                }
                if (q != q0 + 10 + size - 4) return null;
            }
            q0 += 10 + size;
        }
        if (queue.Count == 0) return null;

        if (!table.Any(t => t.Value == castleNameId) || baseName.Length > 255) return null;
        var outS = new MemoryStream();
        outS.Write(d, 0, 4); outS.Write(BitConverter.GetBytes(n), 0, 4);
        foreach (var t in table)
        {
            byte[] nb = Encoding.ASCII.GetBytes(t.Value == castleNameId ? baseName : t.Key);
            outS.WriteByte((byte)nb.Length); outS.Write(nb, 0, nb.Length); outS.Write(BitConverter.GetBytes(t.Value), 0, 4);
        }
        var castleQueue = queue.ToDictionary(kv => kv.Key, kv => new Queue<string>(kv.Value), StringComparer.OrdinalIgnoreCase);
        while (p + 10 <= d.Length)
        {
            uint cid = BitConverter.ToUInt32(d, p); int size = BitConverter.ToInt32(d, p + 6);
            if (cid == castle)
            {
                var cb = new MemoryStream();
                int r = p + 10, cnt = BitConverter.ToInt32(d, r + 4);
                cb.Write(d, r, 8); r += 8;
                for (int i = 0; i < cnt; i++)
                {
                    int l1 = BitConverter.ToUInt16(d, r); cb.Write(d, r, 2 + l1); r += 2 + l1;
                    int l = BitConverter.ToUInt16(d, r); string tmpl = Encoding.ASCII.GetString(d, r + 2, l);
                    byte[] nb = Encoding.ASCII.GetBytes(castleQueue[tmpl].Dequeue());
                    cb.Write(BitConverter.GetBytes((ushort)nb.Length), 0, 2); cb.Write(nb, 0, nb.Length);
                    cb.Write(d, r + 2 + l, 24); r += 2 + l + 24;
                }
                cb.Write(d, r, p + 10 + size - r);
                outS.Write(d, p, 6); outS.Write(BitConverter.GetBytes((int)cb.Length), 0, 4); cb.WriteTo(outS);
                p += 10 + size; continue;
            }
            if (cid == heightMap || cid == blendTiles) { p += 10 + size; continue; }   // terrain: not read for AI bases
            if (cid != objList) { outS.Write(d, p, 10 + size); p += 10 + size; continue; }
            var body = new MemoryStream();
            int q = p + 10, end = q + size;
            while (q < end)
            {
                int osz = BitConverter.ToInt32(d, q + 6), b = q + 10;
                int l = BitConverter.ToUInt16(d, b + 20);
                string tmpl = Encoding.ASCII.GetString(d, b + 22, l), nw = tmpl;
                if (queue.ContainsKey(tmpl) && queue[tmpl].Count > 0) nw = queue[tmpl].Dequeue();
                byte[] nb = Encoding.ASCII.GetBytes(nw);
                body.Write(d, q, 6);                                            // chunk id + version
                body.Write(BitConverter.GetBytes(osz - l + nb.Length), 0, 4);
                body.Write(d, b, 20);
                body.Write(BitConverter.GetBytes((ushort)nb.Length), 0, 2);
                body.Write(nb, 0, nb.Length);
                body.Write(d, b + 22 + l, osz - 22 - l);
                q = b + osz;
            }
            if (q != end) return null;
            outS.Write(d, p, 6); outS.Write(BitConverter.GetBytes((int)body.Length), 0, 4);
            body.WriteTo(outS);
            p = end;
        }
        return p == d.Length ? outS.ToArray() : null;
    }

    static string Load(Dictionary<string, KeyValuePair<string, BigArchive.Entry>> idx, Dictionary<string, byte[]> outFiles, string path)
    {
        if (outFiles.ContainsKey(path)) return L1.GetString(outFiles[path]);
        KeyValuePair<string, BigArchive.Entry> e;
        if (!idx.TryGetValue(path, out e)) return null;
        return L1.GetString(BigArchive.ReadEntry(e.Key, e.Value));
    }

    static string Block(string text, string name)
    {
        var m = Regex.Match(text, @"^PlayerTemplate[ \t]+" + name + @"\b.*?^End[^\r\n]*", RegexOptions.Multiline | RegexOptions.Singleline);
        return m.Success ? m.Value : null;
    }

    static List<string> List(string block, string key)
    {
        var m = Regex.Match(block, @"^[ \t]*" + key + @"[ \t]*=[ \t]*([^\r\n]*)", RegexOptions.Multiline);
        if (!m.Success) return new List<string>();
        string v = m.Groups[1].Value;
        int cut = v.IndexOfAny(new[] { ';', '/' });
        if (cut >= 0) v = v.Substring(0, cut);
        return v.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).ToList();
    }

    static string SetKey(string block, string key, string value)
    {
        return Regex.Replace(block, @"^([ \t]*" + key + @"[ \t]*=)[^\r\n]*", m => m.Groups[1].Value + " " + value, RegexOptions.Multiline);
    }

    static string Porter(string block)
    {
        var m = Regex.Match(block, @"^[ \t]*StartingUnit\d[ \t]*=[ \t]*(\w*Porter)\b", RegexOptions.Multiline);
        return m.Success ? m.Groups[1].Value : null;
    }

    // Hero menu: replace everything after "Command_CreateAHeroReviveSlot" with GenericReviveSlot1..n + RadialBack
    static string ExtendHeroMenu(string cs, string setName, out int n)
    {
        n = 0; int count = 0;
        var rx = new Regex(@"^CommandSet[ \t]+" + setName + @"\b.*?^End", RegexOptions.Multiline | RegexOptions.Singleline);
        string result = rx.Replace(cs, m =>
        {
            var lines = Regex.Split(m.Value, @"\r?\n").ToList();
            int cahIdx = -1, cahLine = -1;
            for (int i = 0; i < lines.Count; i++)
            {
                var lm = Regex.Match(lines[i], @"^\s*(\d+)\s*=\s*Command_CreateAHeroReviveSlot\b");
                if (lm.Success) { cahIdx = int.Parse(lm.Groups[1].Value); cahLine = i; }
            }
            if (cahLine < 0) return m.Value;
            count = Math.Min(11, 26 - cahIdx);
            var outL = lines.Take(cahLine + 1).ToList();
            for (int s = 1; s <= count; s++) outL.Add("\t" + (cahIdx + s) + "\t= Command_GenericReviveSlot" + s);
            outL.Add("\t" + (cahIdx + count + 1) + "\t= Command_RadialBack");
            outL.Add("End");
            return string.Join("\r\n", outL);
        }, 1);
        n = count;
        return result;
    }

    // Language -> lotr.str from the last archive "lang\<Language>*.big" (that one wins in the game)
    static Dictionary<string, byte[]> FindAllStr(string dir)
    {
        var res = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        string lang = Path.Combine(dir, "lang");
        if (!Directory.Exists(lang)) return res;
        var all = Directory.GetFiles(lang, "*.big").Select(Path.GetFileName)
            .Where(f => !Program.IsOwnArchive(f)).ToList();
        var names = new[] { "English", "German", "French", "Spanish", "Italian", "Dutch", "Swedish", "Norwegian", "Polish", "Russian", "Turkish", "Czech", "Hungarian", "Finnish", "Danish", "Portuguese", "Brazilian", "Chinese", "Korean", "Japanese", "Greek" };
        foreach (var n in names)
        {
            foreach (var f in all.Where(f => f.StartsWith(n, StringComparison.OrdinalIgnoreCase))
                                 .OrderByDescending(f => f.ToLowerInvariant(), StringComparer.Ordinal))
            {
                byte[] d = null;
                try { d = BigArchive.ReadEntry(Path.Combine(lang, f), StrPath); } catch { }
                // empty lotr.str = language uses lotr.csf (e.g. Russian) -> leave it alone
                if (d != null) { if (d.Length > 1000) res[n] = d; break; }
            }
        }
        return res;
    }

    static byte[] FindStr(string dir, out string langPrefix, out string fromBig)
    {
        langPrefix = null; fromBig = null;
        string lang = Path.Combine(dir, "lang");
        if (!Directory.Exists(lang)) return null;
        var all = Directory.GetFiles(lang, "*.big").Select(Path.GetFileName).ToList();
        // Language = base archive without "Audio"/"patch" in its name, e.g. German.big
        var baseBig = all.FirstOrDefault(f => f.IndexOf("audio", StringComparison.OrdinalIgnoreCase) < 0
            && f.IndexOf("patch", StringComparison.OrdinalIgnoreCase) < 0 && !Program.IsOwnArchive(f));
        if (baseBig == null) return null;
        langPrefix = Path.GetFileNameWithoutExtension(baseBig);
        string prefix = langPrefix;
        foreach (var f in all.Where(f => f.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && !Program.IsOwnArchive(f))
                             .OrderByDescending(f => f.ToLowerInvariant(), StringComparer.Ordinal))
        {
            byte[] d = null;
            try { d = BigArchive.ReadEntry(Path.Combine(lang, f), StrPath); } catch { }
            if (d != null) { fromBig = f; return d; }
        }
        return null;
    }

    // Replace the text of a label (or append it if missing)
    static string SetStr(string t, string label, string value)
    {
        var rx = new Regex(@"^(" + Regex.Escape(label) + @"[ \t]*\r?\n[ \t]*)""[^""]*""", RegexOptions.Multiline | RegexOptions.IgnoreCase);
        if (rx.IsMatch(t)) return rx.Replace(t, m => m.Groups[1].Value + "\"" + value + "\"", 1);
        return t + "\r\n" + label + "\r\n\"" + value + "\"\r\nEND\r\n";
    }

    static string StrValue(byte[] str, string label)
    {
        if (str == null) return null;
        string t = L1.GetString(str);
        var m = Regex.Match(t, @"^" + Regex.Escape(label) + @"[ \t]*\r?\n[ \t]*""([^""]*)""", RegexOptions.Multiline | RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value : null;
    }
}

// ---------- game.dat patch: Handicap column -> "Army 2" ----------
// Reverse engineering (game.dat of patch 1.09 v3.01, MD5 see KnownMd5):
//  0x83e253  fills the handicap list for each player row (0, -5 ... -95 %)
//            -> hook at 0x83e276: "None" + the 6 factions instead; entry value = -5 * faction index
//            (a valid handicap value, so it passes unchanged through menu, LAN and save games)
//  0x6444be  resolves "Random" factions at game start (runs before the players are created)
//            -> hook at 0x64459e: Army 1 + Army 2 -> combined faction (written directly into the slot),
//               handicap always reset to 0 (slot: +0x18 faction, +0x20 handicap)
//  0x6af9e5  Player::init(PlayerTemplate*) -> hook remembers the template per player index
//  0x8e9839  AI player creation looks up the ArmyDefinition by side -> hook tries the template name first
//            (skirmish AI army per combined faction, see FactionCombiner.AddComboArmies)
//  0x9ae29b  AI base selection looks up the AIBase list by side -> hook tries the template name first
//            (mixed base plans per combined faction, see FactionCombiner.AddComboBases)
//  0x8ecc75  AI task loop gives a building task the closest idle builder -> hook picks the closest idle
//            builder that can build the task's building
// New code and tables are appended to the last (executable) PE section.
static class GameDatPatcher
{
    const string KnownMd5 = "c05b449bac520862a259b62fe0ae0b2f";
    const string BackupName = "game.dat.mixedarmy-original";
    const string LegacyBackupName = "game.dat.kp-original";   // before 1.4.0

    // Path of the backup; a backup with the old name is renamed first
    static string BackupPath(string dir)
    {
        string bk = Path.Combine(dir, BackupName), old = Path.Combine(dir, LegacyBackupName);
        if (!File.Exists(bk) && File.Exists(old)) File.Move(old, bk);
        return bk;
    }
    const int AllCode = 1;   // Army 2 value -5 = "All factions" (faction 1 = FactionNeutral is never selectable)

    const uint HookPop = 0x83e276, PopBack = 0x83e2e0;
    const uint HookStart = 0x64459e, StartBack = 0x6447ac;
    const uint FnColor = 0x781373, FnClear = 0x72273b, FnListBox = 0x722dc5, FnAdd = 0x72295a, FnSetTemplate = 0x800e33;
    const uint GColors = 0xe022f4, GGameText = 0xdff0bc;
    static readonly byte[] OrigPop = { 0x8b, 0x0d, 0xf4, 0x22, 0xe0, 0x00 };
    static readonly byte[] OrigStart = { 0x8b, 0x73, 0x18, 0xe9, 0x06, 0x02, 0x00, 0x00 };
    // Army list (0x8424e7) and random pick (0x6444be) both check "PlayableSide" (+0x151);
    // additionally skip all combined factions there (index >= first combined faction).
    const uint HookList = 0x8426b2, ListSkip = 0x84272b, ListGo = 0x8426bb;
    const uint HookRand = 0x644546, RandSkip = 0x64455b, RandGo = 0x64454f;
    static readonly byte[] OrigList = { 0x80, 0xbe, 0x51, 0x01, 0x00, 0x00, 0x00, 0x74, 0x70 };
    static readonly byte[] OrigRand = { 0x80, 0xbe, 0x51, 0x01, 0x00, 0x00, 0x00, 0x74, 0x0c };
    // Player::init(PlayerTemplate*) (0x6af9a0..): remember the template per player index (+0x54).
    const uint HookPInit = 0x6af9e5, PInitBack = 0x6af9ea;
    static readonly byte[] OrigPInit = { 0x8b, 0x45, 0x08, 0x3b, 0xc6 };   // mov eax,[ebp+8]; cmp eax,esi
    // AI player creation (0x8e9823, edi = Player): ArmyDefinition lookup by side (0x81f474). The hook first
    // looks up the template's name key (PlayerTemplate+0x10) in the ArmyDefinition map ([0xe0312c]+0xc, find 0x6888d4).
    const uint HookArmy = 0x8e9839, ArmyBack = 0x8e9845, GArmyStore = 0xe0312c, FnArmyBySide = 0x81f474, FnKeyMapFind = 0x6888d4;
    static readonly byte[] OrigArmy = { 0x8b, 0x0d, 0x2c, 0x31, 0xe0, 0x00, 0x50, 0xe8, 0x2f, 0x5c, 0xf3, 0xff };
    // AI base selection (0x9ae29b): call AIBaseStore::getBasesForSide(&player side, list) (0x81e912, thiscall,
    // map [0xe03124]+0x20). The call goes to CAVE_BASE, which tries the template name key first.
    const uint HookBase = 0x9ae29b, FnBasesBySide = 0x81e912, FnBasesFound = 0x81e939, GBaseStore = 0xe03124;
    // AI task loop (0x8ecc75, edi = task): a building task gets the closest idle builder of the player
    // (AIDozerManager::findClosest 0x999870, thiscall: &pos, flag), no matter which faction it belongs to; the
    // task check then fails if that builder cannot build the task's template, and the task is skipped. The call
    // goes to CAVE_DOZER, which only considers builders that can build the template (BuildAssistant
    // isPossibleToMakeUnit, vtable +0x64) and falls back to the original function.
    const uint HookDozer = 0x8ecc75, FnClosestDozer = 0x999870, GThingFactory = 0xdff000, FnFindTemplate = 0x6d06ca;
    const uint GGameLogic = 0xdfe78c, FnFindObject = 0x449dc5, FnTestStatus = 0x44e536, GBuildAssistant = 0xe027b8;

    static string Md5(byte[] d)
    {
        using (var m = System.Security.Cryptography.MD5.Create())
            return BitConverter.ToString(m.ComputeHash(d)).Replace("-", "").ToLowerInvariant();
    }

    // Patched = jump instead of the original instruction at both hooks
    static bool IsPatched(byte[] d)
    {
        try { return d[VaToOff(d, HookPop)] == 0xe9 && d[VaToOff(d, HookStart)] == 0xe9; }
        catch { return false; }
    }

    // Returns the unmodified game.dat (current file or backup)
    static byte[] Original(string dir, out string why)
    {
        why = null;
        string gd = Path.Combine(dir, "game.dat");
        if (!File.Exists(gd)) { why = "keine game.dat"; return null; }
        byte[] d = File.ReadAllBytes(gd);
        if (IsPatched(d))
        {
            // read only (also used by the export, which must not change the game folder)
            string bk = Path.Combine(dir, BackupName);
            if (!File.Exists(bk)) bk = Path.Combine(dir, LegacyBackupName);
            if (!File.Exists(bk)) { why = "Sicherung " + BackupName + " fehlt"; return null; }
            d = File.ReadAllBytes(bk);
        }
        if (Md5(d) != KnownMd5) { why = "unbekannte game.dat-Version"; return null; }
        return d;
    }

    public static bool CanPatch(string dir, out string why) { return Original(dir, out why) != null; }

    public static void Remove(string dir, Action<string> log)
    {
        string gd = Path.Combine(dir, "game.dat"), bk = BackupPath(dir);
        if (!File.Exists(gd) || !IsPatched(File.ReadAllBytes(gd))) return;
        if (!File.Exists(bk)) throw new Exception("game.dat ist gepatcht, aber die Sicherung " + BackupName + " fehlt.");
        File.Copy(bk, gd, true);
        log("game.dat wiederhergestellt (Handicap-Spalte wieder normal).");
    }

    public static void Apply(string dir, List<string> order, List<string[]> pairs, Action<string> log, string outPath = null)
    {
        string why;
        byte[] orig = Original(dir, out why);
        if (orig == null) throw new Exception("game.dat kann nicht gepatcht werden: " + why);
        string gd = outPath ?? Path.Combine(dir, "game.dat"), bk = outPath == null ? BackupPath(dir) : null;
        if (outPath == null && !IsPatched(File.ReadAllBytes(gd))) File.WriteAllBytes(bk, orig);

        int n = order.Count;
        if (n > 120) throw new Exception("Zu viele Voelker (" + n + ").");
        Func<string, int> ix = name => order.FindIndex(x => string.Equals(x, name, StringComparison.OrdinalIgnoreCase));
        foreach (var f in FactionCombiner.BaseFactions)
            if (ix(f) <= AllCode || ix(f) > 20) throw new Exception("Volk " + f + " hat unerwartete Nummer " + ix(f) + ".");

        byte[] d = (byte[])orig.Clone();
        int pe = BitConverter.ToInt32(d, 0x3c);
        int nsec = BitConverter.ToUInt16(d, pe + 6), optSize = BitConverter.ToUInt16(d, pe + 20);
        int opt = pe + 24, tab = opt + optSize;
        uint imageBase = BitConverter.ToUInt32(d, opt + 28);
        uint secAlign = BitConverter.ToUInt32(d, opt + 32), fileAlign = BitConverter.ToUInt32(d, opt + 36);
        uint sizeOfImage = BitConverter.ToUInt32(d, opt + 56), sizeOfHeaders = BitConverter.ToUInt32(d, opt + 60);
        int last = tab + (nsec - 1) * 40;
        uint lVs = BitConverter.ToUInt32(d, last + 8), lVa = BitConverter.ToUInt32(d, last + 12);
        uint lRs = BitConverter.ToUInt32(d, last + 16), lRp = BitConverter.ToUInt32(d, last + 20);
        uint lCh = BitConverter.ToUInt32(d, last + 36);
        if ((lCh & 0x20000000) == 0) throw new Exception("Letzter Abschnitt von game.dat ist nicht ausfuehrbar.");
        uint cOff = Align(Math.Max(lVs, lRs), secAlign);           // after everything the section used so far
        for (long k = lRp + lRs; k < d.Length; k++) if (d[k] != 0) throw new Exception("game.dat hat Daten am Dateiende.");
        uint secVa = imageBase + lVa + cOff;
        // --- contents of the new code
        var code = new List<byte>();
        Func<uint> here = () => secVa + (uint)code.Count;
        Action<byte[]> emit = b => code.AddRange(b);
        Action<uint> u32 = v => code.AddRange(BitConverter.GetBytes(v));
        Action<byte, uint> rel = (op, target) => { code.Add(op); uint next = here() + 4; u32(target - next); };

        const int OffPop = 0x000, OffStart = 0x100, OffList = 0x180, OffRand = 0x1c0, OffEntries = 0x200, OffLabels = 0x280, OffTable = 0x400;
        uint entries = secVa + OffEntries, table = secVa + OffTable;

        // CAVE_POP: fill the "Army 2" list (esi = &combo box of the row; ebx/edi free)
        emit(new byte[] { 0x8b, 0x0d }); u32(GColors);            // mov ecx,[TheColors]
        emit(new byte[] { 0x6a, 0xff }); rel(0xe8, FnColor);       // push -1; call getColor
        emit(new byte[] { 0x8b, 0xf8 });                           // mov edi,eax
        emit(new byte[] { 0xff, 0x36 }); rel(0xe8, FnClear);       // push [esi]; call clear
        emit(new byte[] { 0x59, 0x33, 0xdb });                     // pop ecx; xor ebx,ebx
        int loop = code.Count;
        emit(new byte[] { 0x8b, 0x04, 0xdd }); u32(entries);       // mov eax,[ebx*8+entries]
        emit(new byte[] { 0x85, 0xc0, 0x74, 0x00 }); int jzPos = code.Count - 1; // test eax,eax; jz done
        emit(new byte[] { 0xff, 0x77, 0x10, 0x51, 0x8b, 0xd4 });   // push [edi+10]; push ecx; mov edx,esp
        emit(new byte[] { 0x8b, 0x0d }); u32(GGameText);           // mov ecx,[TheGameText]
        emit(new byte[] { 0x6a, 0x00, 0x50, 0x52, 0x8b, 0x01, 0xff, 0x50, 0x3c }); // push 0; push eax; push edx; mov eax,[ecx]; call [eax+3c]
        emit(new byte[] { 0xff, 0x36 }); rel(0xe8, FnListBox);     // push [esi]; call
        emit(new byte[] { 0xff, 0x34, 0xdd }); u32(entries + 4);   // push [ebx*8+entries+4]
        emit(new byte[] { 0x50, 0xff, 0x36 }); rel(0xe8, FnAdd);   // push eax; push [esi]; call addEntry
        emit(new byte[] { 0x83, 0xc4, 0x18, 0x43, 0xeb, 0x00 });   // add esp,18; inc ebx; jmp loop
        code[code.Count - 1] = (byte)(loop - code.Count);
        code[jzPos] = (byte)(code.Count - (jzPos + 1));
        rel(0xe9, PopBack);                                         // jmp back
        if (code.Count > OffStart) throw new Exception("Code zu gross");
        while (code.Count < OffStart) code.Add(0xcc);

        // CAVE_START: ebx = player slot
        var skips = new List<int>();
        Action<byte> jcc = op => { code.Add(op); code.Add(0); skips.Add(code.Count - 1); };
        emit(new byte[] { 0x8b, 0x43, 0x20, 0x83, 0x63, 0x20, 0x00 }); // mov eax,[ebx+20]; and [ebx+20],0
        emit(new byte[] { 0x8b, 0x4b, 0x18, 0x83, 0xf9, (byte)n }); jcc(0x73); // mov ecx,[ebx+18]; cmp ecx,n; jae skip
        emit(new byte[] { 0xf7, 0xd8, 0x85, 0xc0 }); jcc(0x7e);           // neg eax; test eax,eax; jle skip
        emit(new byte[] { 0x33, 0xd2, 0xbe, 5, 0, 0, 0, 0xf7, 0xf6, 0x85, 0xd2 }); jcc(0x75); // xor edx,edx; mov esi,5; div esi; test edx,edx; jnz skip
        emit(new byte[] { 0x83, 0xf8, (byte)n }); jcc(0x73);              // cmp eax,n; jae skip
        emit(new byte[] { 0x6b, 0xc9, (byte)n, 0x03, 0xc8 });              // imul ecx,ecx,n; add ecx,eax
        emit(new byte[] { 0x0f, 0xb6, 0x81 }); u32(table);                 // movzx eax,byte [ecx+table]
        emit(new byte[] { 0x3d, 0xff, 0, 0, 0 }); jcc(0x74);               // cmp eax,ff; je skip
        // Write the template directly: GameSlot::setPlayerTemplate (0x800e33) replaces templates that are not
        // registered as playable with the first playable one (Men).
        emit(new byte[] { 0x89, 0x43, 0x18 });                             // mov [ebx+18],eax
        foreach (int s in skips) code[s] = (byte)(code.Count - (s + 1));
        emit(new byte[] { 0x8b, 0x73, 0x18 }); rel(0xe9, StartBack);       // mov esi,[ebx+18]; jmp back

        uint firstCombo = (uint)pairs.Select(p => ix(p[2])).Min();
        // CAVE_LIST: esi = Template, ebx = Index
        if (code.Count > OffList) throw new Exception("Code zu gross");
        while (code.Count < OffList) code.Add(0xcc);
        emit(new byte[] { 0x80, 0xbe, 0x51, 0x01, 0, 0, 0, 0x0f, 0x84 }); u32(ListSkip - (here() + 4)); // cmp [esi+151],0; je skip
        emit(new byte[] { 0x81, 0xfb }); u32(firstCombo);                                          // cmp ebx,first
        emit(new byte[] { 0x0f, 0x8d }); u32(ListSkip - (here() + 4));                             // jge skip
        rel(0xe9, ListGo);
        // CAVE_RAND: esi = Template, [ebp-10] = Index
        if (code.Count > OffRand) throw new Exception("Code zu gross");
        while (code.Count < OffRand) code.Add(0xcc);
        emit(new byte[] { 0x80, 0xbe, 0x51, 0x01, 0, 0, 0, 0x0f, 0x84 }); u32(RandSkip - (here() + 4));
        emit(new byte[] { 0x81, 0x7d, 0xf0 }); u32(firstCombo);                                    // cmp [ebp-10],first
        emit(new byte[] { 0x0f, 0x8d }); u32(RandSkip - (here() + 4));
        rel(0xe9, RandGo);
        if (code.Count > OffEntries) throw new Exception("Code zu gross");
        while (code.Count < OffEntries) code.Add(0);

        // list entries: label pointer + value
        var labels = new List<KeyValuePair<string, int>> { new KeyValuePair<string, int>("APT:KPArmee2None", 0) };
        foreach (var f in FactionCombiner.BaseFactions) labels.Add(new KeyValuePair<string, int>("INI:" + f, -5 * ix(f)));
        labels.Add(new KeyValuePair<string, int>("APT:KPArmee2All", -5 * AllCode));
        var lab = new List<byte>();
        foreach (var l in labels)
        {
            u32(secVa + OffLabels + (uint)lab.Count); u32((uint)l.Value);
            lab.AddRange(Encoding.ASCII.GetBytes(l.Key)); lab.Add(0);
        }
        u32(0); u32(0);
        if (code.Count > OffLabels || lab.Count > OffTable - OffLabels) throw new Exception("Tabelle zu gross");
        while (code.Count < OffLabels) code.Add(0);
        code.AddRange(lab);
        while (code.Count < OffTable) code.Add(0);

        // combo table [first faction * n + second faction] -> combined faction
        var t = Enumerable.Repeat((byte)0xff, n * n).ToArray();
        foreach (var p in pairs)
        {
            int a = ix(p[0]), b = p[1] == FactionCombiner.AllMarker ? AllCode : ix(p[1]), c = ix(p[2]);
            if (a < 0 || b < 0 || c < 0 || c > 254) throw new Exception("Kombi " + p[2] + " nicht gefunden.");
            t[a * n + b] = (byte)c;
        }
        code.AddRange(t);

        // per-player template table (32 entries) and the two AI caves
        while (code.Count % 16 != 0) code.Add(0);
        uint ptab = here();
        for (int k = 0; k < 32 * 4; k++) code.Add(0);
        // CAVE_PINIT: ebx = Player, [ebp+8] = template (or null)
        uint cavePInit = here();
        emit(new byte[] { 0x8b, 0x45, 0x08, 0x51, 0x8b, 0x4b, 0x54, 0x83, 0xe1, 0x1f }); // mov eax,[ebp+8]; push ecx; mov ecx,[ebx+54]; and ecx,1f
        emit(new byte[] { 0x89, 0x04, 0x8d }); u32(ptab);                                    // mov [ptab+ecx*4],eax
        emit(new byte[] { 0x59, 0x3b, 0xc6 }); rel(0xe9, PInitBack);                         // pop ecx; cmp eax,esi; jmp back
        // CAVE_ARMY: edi = Player, eax = &player side; result: eax = ArmyDefinition
        uint caveArmy = here();
        emit(new byte[] { 0x50, 0x8b, 0x47, 0x54, 0x83, 0xe0, 0x1f });                    // push eax; mov eax,[edi+54]; and eax,1f
        emit(new byte[] { 0x8b, 0x04, 0x85 }); u32(ptab);                                    // mov eax,[ptab+eax*4]
        emit(new byte[] { 0x85, 0xc0, 0x74, 0x00 }); int jz1 = code.Count - 1;              // test eax,eax; jz orig
        emit(new byte[] { 0xff, 0x70, 0x10, 0x54, 0x8b, 0x0d }); u32(GArmyStore);           // push [eax+10]; push esp; mov ecx,[store]
        emit(new byte[] { 0x83, 0xc1, 0x0c }); rel(0xe8, FnKeyMapFind);                     // add ecx,0c; call find
        emit(new byte[] { 0x59, 0x85, 0xc0, 0x74, 0x00 }); int jz2 = code.Count - 1;        // pop ecx; test eax,eax; jz orig
        emit(new byte[] { 0x8b, 0x40, 0x08, 0x59 }); rel(0xe9, ArmyBack);                   // mov eax,[eax+8]; pop ecx; jmp back
        code[jz1] = (byte)(code.Count - (jz1 + 1)); code[jz2] = (byte)(code.Count - (jz2 + 1));
        emit(new byte[] { 0x58, 0x8b, 0x0d }); u32(GArmyStore);                             // orig: pop eax; mov ecx,[store]
        emit(new byte[] { 0x50 }); rel(0xe8, FnArmyBySide); rel(0xe9, ArmyBack);            // push eax; call; jmp back
        // CAVE_BASE (called instead of 0x81e912): [esp+4] = &player side (Player+0x58), [esp+8] = result list
        uint caveBase = here();
        emit(new byte[] { 0x8b, 0x44, 0x24, 0x04, 0x8b, 0x40, 0xfc, 0x83, 0xe0, 0x1f });   // mov eax,[esp+4]; mov eax,[eax-4] (Player+0x54); and eax,1f
        emit(new byte[] { 0x8b, 0x04, 0x85 }); u32(ptab);                                    // mov eax,[ptab+eax*4]
        emit(new byte[] { 0x85, 0xc0, 0x74, 0x00 }); int jb1 = code.Count - 1;              // test eax,eax; jz orig
        emit(new byte[] { 0x51, 0xff, 0x70, 0x10, 0x54, 0x8b, 0x0d }); u32(GBaseStore);     // push ecx; push [eax+10]; push esp; mov ecx,[store]
        emit(new byte[] { 0x83, 0xc1, 0x20 }); rel(0xe8, FnKeyMapFind);                     // add ecx,20; call find
        emit(new byte[] { 0x5a, 0x59, 0x85, 0xc0, 0x74, 0x00 }); int jb2 = code.Count - 1;  // pop edx; pop ecx; test eax,eax; jz orig
        emit(new byte[] { 0x55, 0x8b, 0xec, 0x57 }); rel(0xe9, FnBasesFound);               // push ebp; mov ebp,esp; push edi; jmp (edi = eax there)
        code[jb1] = (byte)(code.Count - (jb1 + 1)); code[jb2] = (byte)(code.Count - (jb2 + 1));
        rel(0xe9, FnBasesBySide);                                                           // orig: jmp getBasesForSide

        // CAVE_DOZER (called instead of 0x999870): ecx = builder manager (+0 list of object ids), [esp+4] = &pos,
        // [esp+8] = flag, edi = task (template name at +0xc). Returns the object id of the builder.
        uint caveDozer = here();
        var jFall = new List<int>(); var jNext = new List<int>();
        Action<byte[], List<int>> j32 = (op, lst) => { emit(op); lst.Add(code.Count); u32(0); };
        emit(new byte[] { 0x55, 0x8b, 0xec, 0x83, 0xec, 0x10, 0x53, 0x56, 0x57 });        // push ebp; mov ebp,esp; sub esp,10; push ebx/esi/edi
        emit(new byte[] { 0x89, 0x4d, 0xfc, 0x8d, 0x47, 0x0c, 0x50, 0x8b, 0x0d }); u32(GThingFactory); // mov [ebp-4],ecx; lea eax,[edi+c]; push eax; mov ecx,[factory]
        rel(0xe8, FnFindTemplate);                                                          // call findTemplate(&name)
        emit(new byte[] { 0x85, 0xc0 }); j32(new byte[] { 0x0f, 0x84 }, jFall);            // test eax,eax; jz fallback
        emit(new byte[] { 0x89, 0x45, 0xf8, 0x83, 0x65, 0xf4, 0x00 });                     // mov [ebp-8],eax; and [ebp-c],0
        emit(new byte[] { 0xc7, 0x45, 0xf0 }); u32(0x7f7fffff);                            // mov [ebp-10],FLT_MAX
        emit(new byte[] { 0x8b, 0x4d, 0xfc, 0x8b, 0x19, 0x8b, 0x33 });                     // mov ecx,[ebp-4]; mov ebx,[ecx]; mov esi,[ebx]
        int dLoop = code.Count;
        var jDone = new List<int>();
        emit(new byte[] { 0x3b, 0xf3 }); j32(new byte[] { 0x0f, 0x84 }, jDone);            // cmp esi,ebx; je done
        emit(new byte[] { 0xff, 0x76, 0x08, 0x8b, 0x0d }); u32(GGameLogic);                // push [esi+8]; mov ecx,[logic]
        rel(0xe8, FnFindObject);                                                            // call findObjectByID
        emit(new byte[] { 0x85, 0xc0 }); j32(new byte[] { 0x0f, 0x84 }, jNext);            // test eax,eax; jz next
        emit(new byte[] { 0x8b, 0xf8, 0x8b, 0x8f, 0x58, 0x02, 0, 0, 0x8b, 0x01 });         // mov edi,eax; mov ecx,[edi+258]; mov eax,[ecx]
        emit(new byte[] { 0xff, 0x90, 0x74, 0x01, 0, 0, 0x8b, 0x10, 0x8b, 0xc8, 0xff, 0x52, 0x20 }); // call [eax+174]; mov edx,[eax]; mov ecx,eax; call [edx+20]
        emit(new byte[] { 0x84, 0xc0 }); j32(new byte[] { 0x0f, 0x85 }, jNext);            // test al,al; jnz next (busy)
        emit(new byte[] { 0x6a, 0x5a, 0x8b, 0xcf }); rel(0xe8, FnTestStatus);              // push 5a; mov ecx,edi; call testStatus
        emit(new byte[] { 0x84, 0xc0, 0x74, 0x0a, 0x80, 0x7d, 0x0c, 0x00 }); j32(new byte[] { 0x0f, 0x84 }, jNext); // test al,al; jz ok; cmp byte [ebp+c],0; je next
        emit(new byte[] { 0x6a, 0xff, 0xff, 0x75, 0xf8, 0x57, 0x8b, 0x0d }); u32(GBuildAssistant); // ok: push -1; push [ebp-8]; push edi; mov ecx,[assistant]
        emit(new byte[] { 0x8b, 0x01, 0xff, 0x50, 0x64, 0x84, 0xc0 }); j32(new byte[] { 0x0f, 0x84 }, jNext); // mov eax,[ecx]; call [eax+64]; test al,al; jz next
        emit(new byte[] { 0x8b, 0x45, 0x08, 0xf3, 0x0f, 0x10, 0x00, 0xf3, 0x0f, 0x5c, 0x47, 0x38 }); // mov eax,[ebp+8]; movss xmm0,[eax]; subss xmm0,[edi+38]
        emit(new byte[] { 0xf3, 0x0f, 0x10, 0x48, 0x04, 0xf3, 0x0f, 0x5c, 0x4f, 0x3c });   // movss xmm1,[eax+4]; subss xmm1,[edi+3c]
        emit(new byte[] { 0xf3, 0x0f, 0x59, 0xc0, 0xf3, 0x0f, 0x59, 0xc9, 0xf3, 0x0f, 0x58, 0xc1 }); // mulss; mulss; addss xmm0,xmm1
        emit(new byte[] { 0x0f, 0x2f, 0x45, 0xf0 }); j32(new byte[] { 0x0f, 0x83 }, jNext); // comiss xmm0,[ebp-10]; jae next
        emit(new byte[] { 0xf3, 0x0f, 0x11, 0x45, 0xf0, 0x8b, 0x46, 0x08, 0x89, 0x45, 0xf4 }); // movss [ebp-10],xmm0; mov eax,[esi+8]; mov [ebp-c],eax
        int dNext = code.Count;
        emit(new byte[] { 0x8b, 0x36, 0xe9 }); u32((uint)(dLoop - (code.Count + 4)));     // next: mov esi,[esi]; jmp loop
        int dDone = code.Count;
        emit(new byte[] { 0x8b, 0x45, 0xf4, 0x85, 0xc0 }); j32(new byte[] { 0x0f, 0x84 }, jFall); // done: mov eax,[ebp-c]; test eax,eax; jz fallback
        emit(new byte[] { 0x5f, 0x5e, 0x5b, 0xc9, 0xc2, 0x08, 0x00 });                     // pop edi/esi/ebx; leave; ret 8
        int dFall = code.Count;
        emit(new byte[] { 0x5f, 0x5e, 0x5b, 0x8b, 0x4d, 0xfc, 0xc9 }); rel(0xe9, FnClosestDozer); // fallback: pop; mov ecx,[ebp-4]; leave; jmp original
        Action<List<int>, int> fix = (lst, target) => { foreach (int at in lst) { var b = BitConverter.GetBytes(target - (at + 4)); for (int k = 0; k < 4; k++) code[at + k] = b[k]; } };
        fix(jFall, dFall); fix(jNext, dNext); fix(jDone, dDone);

        // --- append to the last section
        uint newRaw = cOff + Align((uint)code.Count, fileAlign);
        var outD = new byte[lRp + newRaw];
        Buffer.BlockCopy(d, 0, outD, 0, (int)Math.Min(d.Length, outD.Length));
        Buffer.BlockCopy(code.ToArray(), 0, outD, (int)(lRp + cOff), code.Count);
        PutU32(outD, last + 8, cOff + (uint)code.Count);        // VirtualSize
        PutU32(outD, last + 16, newRaw);                        // SizeOfRawData
        PutU32(outD, opt + 56, Align(lVa + cOff + (uint)code.Count, secAlign)); // SizeOfImage

        // --- set the hooks
        Hook(outD, HookPop, OrigPop, secVa + OffPop);
        Hook(outD, HookStart, OrigStart, secVa + OffStart);
        Hook(outD, HookList, OrigList, secVa + OffList);
        Hook(outD, HookRand, OrigRand, secVa + OffRand);
        Hook(outD, HookPInit, OrigPInit, cavePInit);
        Hook(outD, HookArmy, OrigArmy, caveArmy);
        HookCall(outD, HookBase, FnBasesBySide, caveBase);
        HookCall(outD, HookDozer, FnClosestDozer, caveDozer);

        File.WriteAllBytes(gd, outD);
        log(outPath == null ? "  game.dat gepatcht (Sicherung: " + BackupName + ")." : "  game.dat erzeugt.");
    }

    static void Hook(byte[] d, uint va, byte[] orig, uint target)
    {
        int o = VaToOff(d, va);
        for (int i = 0; i < orig.Length; i++)
            if (d[o + i] != orig[i]) throw new Exception("game.dat: unerwartete Bytes bei 0x" + va.ToString("x"));
        d[o] = 0xe9;
        PutU32(d, o + 1, target - (va + 5));
        for (int i = 5; i < orig.Length; i++) d[o + i] = 0x90;
    }

    static void HookCall(byte[] d, uint va, uint origTarget, uint target)
    {
        int o = VaToOff(d, va);
        if (d[o] != 0xe8 || BitConverter.ToUInt32(d, o + 1) != origTarget - (va + 5)) throw new Exception("game.dat: unerwartete Bytes bei 0x" + va.ToString("x"));
        PutU32(d, o + 1, target - (va + 5));
    }

    static int VaToOff(byte[] d, uint va)
    {
        int pe = BitConverter.ToInt32(d, 0x3c);
        int n = BitConverter.ToUInt16(d, pe + 6), opt = BitConverter.ToUInt16(d, pe + 20);
        uint ib = BitConverter.ToUInt32(d, pe + 24 + 28);
        int tab = pe + 24 + opt;
        for (int i = 0; i < n; i++)
        {
            uint v = BitConverter.ToUInt32(d, tab + i * 40 + 12) + ib, vs = BitConverter.ToUInt32(d, tab + i * 40 + 8);
            uint raw = BitConverter.ToUInt32(d, tab + i * 40 + 20);
            if (va >= v && va < v + vs) return (int)(va - v + raw);
        }
        throw new Exception("Adresse 0x" + va.ToString("x") + " nicht in game.dat");
    }

    static uint Align(uint v, uint a) { return (v + a - 1) / a * a; }
    static void PutU32(byte[] d, int o, uint v) { var b = BitConverter.GetBytes(v); Buffer.BlockCopy(b, 0, d, o, 4); }
}
