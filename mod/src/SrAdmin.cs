// PZA's Service Record for Meitou. Author: PZA. Licence: GPLv3 or later.
// Admin console commands (0.1.11; every PZA multiplayer mod has them, the user 2026-12-13). One console command, `sr`:
//   sr help | status | show <character> | export      anyone; read-only (status in a joined game answers from the server's records view)
//   sr on | off | reset [--yes] | reload                admin: on a world of this machine's own (single player, a server's console) they run here;
//                                                       in a joined game they go to the server as PZAServiceRecord.Net.dll's registered
//                                                       PzaAdminCommand, which the server takes only from a seat whose verified identity is in
//                                                       its pza-admins.txt (Meitou's data folder, multiplayer\; one a line, '#' comments, read
//                                                       again when it changes; a missing file = nobody); its answer comes back in the message line.
// Every admin command and every refusal is logged on the machine that runs it: 'admin: <who> ran "sr <args>" -> <result>' and
// 'admin: refused "sr <args>" from <identity> (not on pza-admins.txt)'. Only the identity is logged.
// AddConsoleCommand exists from Meitou 0.25.0; this assembly is built against 0.20.1, so the command is added by reflection.
using System.Globalization;
using System.Reflection;
using Meitou.Simulation;
using static PZA.ServiceRecord.Meitou.SrText;

namespace PZA.ServiceRecord.Meitou;

public static class SrAdmin
{
    /// <summary>The console command's name (the mod's short key).</summary>
    public const string Key = "sr";

    public const string Usage = "sr help | status | show <character> | export | on | off | reset [--yes] | reload";

    /// <summary>What a refused sender is told (posted by the server to the sender's faction).</summary>
    public const string RefusedText = "admin command: you are not on this server's PZA admin list";

    /// <summary>The mod's folder (reload reads its settings file there).</summary>
    public static string Folder = "";

    /// <summary>Set by PZAServiceRecord.Net.dll (Meitou 0.27.1+): makes the registered admin command (key, args, tick).</summary>
    public static Func<string, string, long, object>? MakeCommand;

    /// <summary>Set by PZAServiceRecord.Net.dll: Meitou's data folder\multiplayer\pza-admins.txt.</summary>
    public static string AdminListPath = "";

    /// <summary>Records are counted in this world (sr on / off; until restart, not saved with the world).</summary>
    public static volatile bool WorldOn = true;

    /// <summary>For the offline check: a stand-in for "is this a server's world" (else read from the running world).</summary>
    public static Func<bool>? ServerOverride { get; set; }

    #region Registering

    /// <summary>Adds `sr` to Meitou's console (0.25.0+); the line to log.</summary>
    public static string Install(object context, string folder)
    {
        Folder = folder;
        try
        {
            var add = context.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .FirstOrDefault(m => m.Name == "AddConsoleCommand" && m.GetParameters().Length == 4);
            if (add is null) return "admin: this Meitou has no mod console commands (0.25.0+): no 'sr' command";
            var run = MakeRunner(add.GetParameters()[3].ParameterType);
            add.Invoke(context, [Key, Usage, "PZA's Service Record: records, admin switches (sr help)", run]);
            return "admin: console command 'sr' added (sr help)";
        }
        catch (Exception e)
        {
            var x = e is TargetInvocationException { InnerException: { } i } ? i : e;
            return $"admin: the console command 'sr' could not be added ({x.GetType().Name}: {x.Message})";
        }
    }

    /// <summary>The console's Func&lt;ConsoleCommandContext, string&gt; for <paramref name="funcType"/> (whatever the context type is called).</summary>
    public static Delegate MakeRunner(Type funcType) =>
        typeof(SrAdmin).GetMethod(nameof(RunConsole), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(funcType.GetGenericArguments()[0]).CreateDelegate(funcType);

    /// <summary>Meitou's ConsoleCommandContext, read by name: Arguments, Enqueue, Tick.</summary>
    static string RunConsole<T>(T c)
    {
        try
        {
            var t = c!.GetType();
            var args = t.GetProperty("Arguments")?.GetValue(c) as IEnumerable<string> ?? [];
            var enqueue = t.GetProperty("Enqueue")?.GetValue(c) as Delegate;
            long tick = t.GetProperty("Tick")?.GetValue(c) is long l ? l : 0;
            return Console([.. args], enqueue is null ? null : cmd => enqueue.DynamicInvoke(cmd), tick);
        }
        catch (Exception e)
        {
            var x = e is TargetInvocationException { InnerException: { } i } ? i : e;
            return $"sr: failed ({x.GetType().Name}: {x.Message})";
        }
    }

    #endregion

    #region The console

    /// <summary>One `sr` line: <paramref name="words"/> after the name; <paramref name="send"/> queues a command (a replica's goes to the server).</summary>
    public static string Console(IReadOnlyList<string> words, Action<object>? send, long tick)
    {
        string sub = words.Count > 0 ? words[0].Trim().ToLowerInvariant() : "help";
        string rest = string.Join(" ", words.Skip(1)).Trim();
        string args = string.Join(" ", words).Trim();
        switch (sub)
        {
            case "help": case "?": case "": return Help();
            case "status": return Status();
            case "show": return Show(rest);
            case "export": return SrWindow.ExportKills();
            case "on": case "off": case "reset": case "reload":
                if (!SrNet.Joined) return Execute(null, args, LocalIdentity());
                if (MakeCommand is null || send is null)
                    return $"sr {args}: admin commands from a joined game need Meitou 0.27.1+ (the networked mod API) on this game and the server";
                send(MakeCommand(Key, args, tick));
                return $"sr {args}: sent to the server; its answer comes back in the message line (only players on its pza-admins.txt may run it)";
            default:
                return $"sr: unknown subcommand '{sub}'. {Usage}";
        }
    }

    /// <summary>The help: who may run what (translated, as the help page's part).</summary>
    public static string Help() => SrStr.T(S_MEITOU_HELP_ADMIN);

    static string Version()
    {
        string v = typeof(SrAdmin).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?";
        int plus = v.IndexOf('+');
        return plus >= 0 ? v[..plus] : v;
    }

    /// <summary>Read-only: version, on/off, counters and a short summary; in a joined game the server's records view.</summary>
    public static string Status()
    {
        string head = $"PZA's Service Record {Version()}";
        if (SrNet.Joined)
        {
            if (SrNet.View is not { } v) return $"{head}: runs on the server; no records view received yet (it needs Meitou 0.27.1+ on this game and the server)";
            return string.Create(CultureInfo.InvariantCulture,
                $"{head}: runs on the server; its records view (tick {v.Tick}): {v.Entries.Count} characters of the players, {SrNet.ReplicaSquad().Count} of them yours");
        }
        lock (SrSystem.Lock)
        {
            var n = SrSystem.Core.N;
            return string.Create(CultureInfo.InvariantCulture,
                $"{head}: records {(WorldOn ? "on" : "off")} (until restart, not saved with the world); {SrSystem.Core.StatsCount} records, " +
                $"{SrWindow.CurrentSquad().Count} of the player's characters, {SrReports.Aar.Reports.Count} reports this session; hits {n.Hits}, " +
                $"downings {n.Downings}, KOs {n.KoSuffered}; multiplayer: {SrNet.NetState}");
        }
    }

    /// <summary>Read-only: one of the player's characters' record by name (exact, else the first containing it), or the selected one.</summary>
    public static string Show(string name)
    {
        var squad = SrWindow.CurrentSquad();
        SrWindow.Person? p = null;
        if (name.Length == 0)
        {
            var sel = PZA.MeitouUi.PzaUi.SelectedCharacters();
            if (sel.Count > 0) { ulong k = SrBridge.Key(sel[0]); p = squad.FirstOrDefault(x => x.Key == k); }
            if (p is null) return "sr show: name one of your characters (sr show <name>), or select one";
        }
        p ??= squad.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase))
              ?? squad.FirstOrDefault(x => x.Name.Contains(name, StringComparison.OrdinalIgnoreCase));
        if (p is null) return $"sr show: no character of yours named '{name}' has a record";
        var s = SrWindow.StatsOf(p.Key) ?? p.S;
        var rows = SrSta.Rows(s, 2);
        return p.Name + ": " + string.Join("; ", rows.Select(r => r.Label + " " + r.Value));
    }

    #endregion

    #region Running an admin subcommand (on the world's machine)

    /// <summary>"single player", or "server" on a server's world.</summary>
    public static string LocalIdentity()
    {
        if (ServerOverride is { } o) return o() ? "server" : "single player";
        try
        {
            var w = SrSystem.CurrentWorld;
            var settings = w?.GetType().GetProperty("Settings")?.GetValue(w);
            return settings?.GetType().GetProperty("Server")?.GetValue(settings) is not null ? "server" : "single player";
        }
        catch
        {
            return "single player";
        }
    }

    /// <summary>
    /// Runs on/off/reset/reload for <paramref name="identity"/> and logs it. Called from the console on a world of this machine's own, and by
    /// PZAServiceRecord.Net.dll's system (the world's inputs phase) for a command from an admin seat. Never throws.
    /// </summary>
    public static string Execute(World? world, string args, string identity)
    {
        string result;
        try { result = Run(args); }
        catch (Exception e) { result = $"failed ({e.GetType().Name}: {e.Message})"; }
        SrLog.Line($"admin: {identity} ran \"{Key} {args}\" -> {result}");
        return result;
    }

    /// <summary>The refusal's log line (the server's allow check).</summary>
    public static void Refused(string args, string identity) =>
        SrLog.Line($"admin: refused \"{Key} {args}\" from {identity} (not on pza-admins.txt)");

    static string Run(string args)
    {
        var words = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string sub = words.Length > 0 ? words[0].ToLowerInvariant() : "";
        switch (sub)
        {
            case "on":
            case "off":
                WorldOn = sub == "on";
                SrNet.Touch();
                return $"records {sub} (until restart; not saved with the world)";
            case "reset":
            {
                bool yes = words.Skip(1).Any(w => w == "--yes");
                int records, mine;
                lock (SrSystem.Lock)
                {
                    records = SrSystem.Core.StatsCount;
                    mine = SrWindow.CurrentSquad().Count;
                    if (!yes)
                        return $"would clear {records} records ({mine} of the player's characters), the Recent lines and the open fight; reports already written and the archive stay. Run: sr reset --yes";
                    SrSystem.Core.ClearAll();
                    SrSave.ResetRecords();
                    SrReports.NewWorld();
                    SrWindow.NewWorld();
                }
                SrNet.Touch();
                return $"cleared {records} records; the next save writes none for the characters loaded now";
            }
            case "reload":
                return Reload();
            default:
                return $"not an admin subcommand ({Usage})";
        }
    }

    /// <summary>Reads pza.servicerecord.settings.json again (the server's own file) and applies what changed; the rules and reports follow.</summary>
    static string Reload()
    {
        var group = SrWindow.Group;
        if (group is null) return "no settings group";
        string path = PZA.MeitouUi.PzaSettings.FileFor(Folder, group.ModId);
        if (!File.Exists(path)) return $"{Path.GetFileName(path)} not found: settings unchanged";
        var saved = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path)) ?? [];
        int changed = 0;
        var refused = new List<string>();
        foreach (var (key, text) in saved)
        {
            var s = group.Settings.FirstOrDefault(x => x.Key == key);
            if (s is null) { refused.Add(key); continue; }
            if (s.Text == text) continue;
            object? v = s.Kind switch
            {
                global::Meitou.Modding.ModSettingKind.Switch => bool.TryParse(text, out bool b) ? b : null,
                global::Meitou.Modding.ModSettingKind.Slider => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && double.IsFinite(d) ? d : null,
                _ => s.Options.Contains(text) ? text : null,
            };
            if (v is null) { refused.Add(key); continue; }
            try { s.Set(v); changed++; }
            catch { refused.Add(key); }
        }
        lock (SrSystem.Lock)
        {
            ServiceRecordMod.Configure(SrSystem.Settings);
            SrReports.LoadPlurals(Folder);
        }
        return $"settings re-read from {Path.GetFileName(path)}: {changed} changed" + (refused.Count > 0 ? $", ignored {string.Join(", ", refused)}" : "");
    }

    #endregion

    #region pza-admins.txt

    static readonly object s_listLock = new();
    static string s_listPath = "";
    static DateTime s_listStamp;
    static long s_listLength = -1;
    static HashSet<string> s_admins = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether <paramref name="identity"/> (a seat's verified PlayerId) is on the server's list. Read again when the file changes;
    /// a missing or unreadable file means nobody.</summary>
    public static bool IsAdmin(string? identity)
    {
        if (string.IsNullOrWhiteSpace(identity)) return false;
        lock (s_listLock)
        {
            Refresh();
            return s_admins.Contains(identity.Trim());
        }
    }

    static void Refresh()
    {
        string path = AdminListPath;
        try
        {
            var fi = new FileInfo(path);
            if (path.Length == 0 || !fi.Exists) { s_admins = new(StringComparer.OrdinalIgnoreCase); s_listPath = path; s_listLength = -1; return; }
            if (path == s_listPath && fi.LastWriteTimeUtc == s_listStamp && fi.Length == s_listLength) return;
            s_admins = Parse(File.ReadAllLines(path));
            s_listPath = path;
            s_listStamp = fi.LastWriteTimeUtc;
            s_listLength = fi.Length;
        }
        catch
        {
            s_admins = new(StringComparer.OrdinalIgnoreCase);
            s_listLength = -1;
        }
    }

    /// <summary>One identity a line; text after '#' and blank lines ignored.</summary>
    public static HashSet<string> Parse(IEnumerable<string> lines)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in lines)
        {
            int hash = raw.IndexOf('#');
            string id = (hash >= 0 ? raw[..hash] : raw).Trim();
            if (id.Length > 0) set.Add(id);
        }
        return set;
    }

    #endregion
}
