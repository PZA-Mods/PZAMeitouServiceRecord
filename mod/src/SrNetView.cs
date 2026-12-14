// PZA's Service Record for Meitou. Author: PZA. Licence: GPLv3 or later.
// Multiplayer, the records extra (0.1.11). The server's world (a dedicated server, or the hidden one behind the Host button) builds the records;
// every player is a replica of it with no world of its own. So the server publishes a small view of them with each snapshot, and players read it:
//   SrNetView    the records of the human factions' characters (the player's faction and every seat's), at most MaxEntries. Rebuilt only
//                after a record changed (Touch: a hit, an event, a reset...; at most every MinRebuildTicks) and, as a safety net for
//                names, posts and squad changes, every CheckTicks; a rebuild whose bytes equal the last view's keeps the last object. So
//                the same object is published until something really changed, and it is encoded once. Immutable once built.
//   Write/Read   its bytes: a format byte, then per character the key, faction, name, animal flag, post and only the record's non-zero fields
//                (a 64-bit presence mask). Damage totals travel as 32-bit floats; long text is capped at a whole entry.
//   Publish      the source's side (PZAServiceRecord.Net.dll's ISnapshotSource, on a server only).
//   FrameJoined  the replica's side: the newest view from the session's snapshot (WorldSnapshot.Extras, read by reflection: this assembly is
//                built against Meitou 0.20.1, which has no extras), and the factions of the replica's own characters.
// The networked API (ModContext.RegisterSnapshotExtra, ISnapshotExtraCodec, ISnapshotSource as a networked extra) exists only from the Meitou
// 0.27.1 nightlies, so it lives in a second assembly, PZAServiceRecord.Net.dll, at the mod folder's root (hashed by the multiplayer mod check)
// and NOT in meitou.json. Install loads it only when ModContext has RegisterSnapshotExtra; on older Meitou nothing touches it.
using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;
using Meitou.Simulation;

namespace PZA.ServiceRecord.Meitou;

/// <summary>One character's record as the server sends it.</summary>
public sealed class SrNetEntry(ulong key, int faction, string name, bool animal, int post, Stats stats)
{
    public ulong Key { get; } = key;
    public int Faction { get; } = faction;
    public string Name { get; } = name;
    public bool Animal { get; } = animal;
    public int Post { get; } = post;

    /// <summary>The record (a copy taken under the core's lock; never changed after).</summary>
    public Stats Stats { get; } = stats;
}

/// <summary>The records extra: what the server's world publishes with each snapshot (snapshot extra 'pza.servicerecord:records').</summary>
public sealed class SrNetView(long tick, SrNetEntry[] entries)
{
    /// <summary>The world tick it was built at.</summary>
    public long Tick { get; } = tick;

    public IReadOnlyList<SrNetEntry> Entries { get; } = entries;

    /// <summary>Its bytes, made once (the same view is published until the next rebuild).</summary>
    internal byte[]? Bytes;
}

public static partial class SrNet
{
    #region The format

    /// <summary>The format byte; a reader refuses any other.</summary>
    public const byte Format = 1;

    /// <summary>At most this many characters in a view.</summary>
    public const int MaxEntries = 256;

    /// <summary>After a record changed, the view is built again at most this often (ticks; a third of a second at 1x).</summary>
    public const int MinRebuildTicks = 10;

    /// <summary>With no change seen, the view is built again this often to catch names, posts and squad changes (10 s at 1x); kept when equal.</summary>
    public const int CheckTicks = 300;

    public const int NameCap = 48, BiggestOnCap = 48, SlaveryCap = 256, KillUnitsCap = 400;

    static readonly (Func<Stats, double> Get, Action<Stats, double> Set)[] s_doubles =
    [
        (s => s.Dealt, (s, v) => s.Dealt = v), (s => s.Taken, (s, v) => s.Taken = v), (s => s.FfDamage, (s, v) => s.FfDamage = v),
        (s => s.BDealt, (s, v) => s.BDealt = v), (s => s.TurretDealt, (s, v) => s.TurretDealt = v),
        (s => s.DmgHead, (s, v) => s.DmgHead = v), (s => s.DmgChest, (s, v) => s.DmgChest = v), (s => s.DmgStomach, (s, v) => s.DmgStomach = v),
        (s => s.DmgArms, (s, v) => s.DmgArms = v), (s => s.DmgLegs, (s, v) => s.DmgLegs = v),
        (s => s.DmgHuman, (s, v) => s.DmgHuman = v), (s => s.DmgRobot, (s, v) => s.DmgRobot = v), (s => s.DmgAnimal, (s, v) => s.DmgAnimal = v),
        (s => s.Biggest, (s, v) => s.Biggest = (float)v),
    ];

    static readonly (Func<Stats, int> Get, Action<Stats, int> Set)[] s_ints =
    [
        (s => s.OneHitKO, (s, v) => s.OneHitKO = v), (s => s.OneHitKill, (s, v) => s.OneHitKill = v), (s => s.KosSuffered, (s, v) => s.KosSuffered = v),
        (s => s.TimesKO, (s, v) => s.TimesKO = v), (s => s.LimbsLost, (s, v) => s.LimbsLost = v), (s => s.Kills, (s, v) => s.Kills = v),
        (s => s.KosDealt, (s, v) => s.KosDealt = v), (s => s.LimbsRemoved, (s, v) => s.LimbsRemoved = v), (s => s.FfHits, (s, v) => s.FfHits = v),
        (s => s.FfKOs, (s, v) => s.FfKOs = v), (s => s.FfLimbs, (s, v) => s.FfLimbs = v), (s => s.Fights, (s, v) => s.Fights = v),
        (s => s.BKills, (s, v) => s.BKills = v), (s => s.BKOs, (s, v) => s.BKOs = v), (s => s.BLimbs, (s, v) => s.BLimbs = v),
        (s => s.B1KO, (s, v) => s.B1KO = v), (s => s.B1Kill, (s, v) => s.B1Kill = v), (s => s.TurretKills, (s, v) => s.TurretKills = v),
        (s => s.TurretKOs, (s, v) => s.TurretKOs = v), (s => s.TurretLimbs, (s, v) => s.TurretLimbs = v), (s => s.KillsHuman, (s, v) => s.KillsHuman = v),
        (s => s.KillsRobot, (s, v) => s.KillsRobot = v), (s => s.KillsAnimal, (s, v) => s.KillsAnimal = v),
        (s => s.KcImported ? 1 : 0, (s, v) => s.KcImported = v != 0),
    ];

    static readonly (Func<Stats, string> Get, Action<Stats, string> Set, int Cap)[] s_texts =
    [
        (s => s.BiggestOn, (s, v) => s.BiggestOn = v, BiggestOnCap), (s => s.Slavery, (s, v) => s.Slavery = v, SlaveryCap),
        (s => s.KillUnits, (s, v) => s.KillUnits = v, KillUnitsCap),
    ];

    /// <summary>Text cut to <paramref name="cap"/> characters; a ';'-separated list is cut after its last whole entry.</summary>
    public static string Cap(string? s, int cap)
    {
        if (string.IsNullOrEmpty(s)) return "";
        if (s.Length <= cap) return s;
        int semi = s.LastIndexOf(';', cap);
        return semi > 0 ? s[..semi] : s[..cap];
    }

    /// <summary>The view's bytes (made once per view).</summary>
    public static byte[] Encode(SrNetView v)
    {
        if (v.Bytes is { } done) return done;
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            w.Write(Format);
            w.Write7BitEncodedInt64(v.Tick);
            int n = Math.Min(v.Entries.Count, MaxEntries);
            w.Write7BitEncodedInt(n);
            for (int i = 0; i < n; i++) WriteEntry(w, v.Entries[i]);
        }
        var bytes = ms.ToArray();
        v.Bytes = bytes;
        return bytes;
    }

    static void WriteEntry(BinaryWriter w, SrNetEntry e)
    {
        var s = e.Stats;
        w.Write(e.Key);
        w.Write7BitEncodedInt(e.Faction + 1);
        w.Write(Cap(e.Name, NameCap));
        w.Write((byte)(e.Animal ? 1 : 0));
        w.Write7BitEncodedInt(e.Post);
        ulong mask = 0;
        int bit = 0;
        foreach (var (get, _) in s_doubles) { if (get(s) != 0) mask |= 1UL << bit; bit++; }
        foreach (var (get, _) in s_ints) { if (get(s) != 0) mask |= 1UL << bit; bit++; }
        foreach (var (get, _, cap) in s_texts) { if (Cap(get(s), cap).Length > 0) mask |= 1UL << bit; bit++; }
        w.Write7BitEncodedInt64((long)mask);
        bit = 0;
        foreach (var (get, _) in s_doubles) { if ((mask & (1UL << bit)) != 0) w.Write((float)get(s)); bit++; }
        foreach (var (get, _) in s_ints) { if ((mask & (1UL << bit)) != 0) w.Write7BitEncodedInt(get(s)); bit++; }
        foreach (var (get, _, cap) in s_texts) { if ((mask & (1UL << bit)) != 0) w.Write(Cap(get(s), cap)); bit++; }
    }

    /// <summary>The codec's Write (PZAServiceRecord.Net.dll).</summary>
    public static void Write(BinaryWriter w, SrNetView v) => w.Write(Encode(v));

    /// <summary>The codec's Read: throws on bytes of another format or out of bounds (Meitou then leaves the extra out and logs it).</summary>
    public static SrNetView Read(BinaryReader r)
    {
        byte f = r.ReadByte();
        if (f != Format) throw new InvalidDataException($"records extra format {f}, this build reads {Format}");
        long tick = r.Read7BitEncodedInt64();
        int n = r.Read7BitEncodedInt();
        if (n < 0 || n > MaxEntries) throw new InvalidDataException($"records extra with {n} characters (at most {MaxEntries})");
        var entries = new SrNetEntry[n];
        for (int i = 0; i < n; i++)
        {
            ulong key = r.ReadUInt64();
            int faction = r.Read7BitEncodedInt() - 1;
            string name = Cap(r.ReadString(), NameCap);
            bool animal = r.ReadByte() != 0;
            int post = r.Read7BitEncodedInt();
            ulong mask = (ulong)r.Read7BitEncodedInt64();
            var s = new Stats();
            int bit = 0;
            foreach (var (_, set) in s_doubles) { if ((mask & (1UL << bit)) != 0) set(s, r.ReadSingle()); bit++; }
            foreach (var (_, set) in s_ints) { if ((mask & (1UL << bit)) != 0) set(s, r.Read7BitEncodedInt()); bit++; }
            foreach (var (_, set, cap) in s_texts) { if ((mask & (1UL << bit)) != 0) set(s, Cap(r.ReadString(), cap)); bit++; }
            if (bit < 64 && (mask >> bit) != 0) throw new InvalidDataException("records extra names a field this build does not know");
            entries[i] = new SrNetEntry(key, faction, name, animal, post, s);
        }
        return new SrNetView(tick, entries);
    }

    /// <summary>The bytes back into a view (the offline check).</summary>
    public static SrNetView Decode(byte[] bytes)
    {
        using var r = new BinaryReader(new MemoryStream(bytes, writable: false), System.Text.Encoding.UTF8);
        return Read(r);
    }

    #endregion

    #region The server's side

    static object? s_pubWorld;
    static long s_pubBuildTick, s_pubChanges = -1;
    static SrNetView? s_pubView;
    static int s_changes;

    /// <summary>Views published (new objects) and builds kept because nothing changed, for status.</summary>
    public static long ViewsPublished, BuildsKept;

    /// <summary>A record (or what the view holds) changed: the next publish builds again.</summary>
    public static void Touch() => Interlocked.Increment(ref s_changes);

    /// <summary>
    /// The view for this snapshot (the source's Publish, on a server's world): the last object until a record changed (<see cref="Touch"/>) or
    /// the <see cref="CheckTicks"/> safety check finds different bytes; a new world builds at once. <paramref name="human"/> says whether a
    /// faction index is a player's (any seat's). Null while the mod is off.
    /// </summary>
    public static SrNetView? Publish(World world, Func<int, bool> human)
    {
        if (!SrSystem.Active) return null;
        return Pick(world, world.Tick, t => Build(world, t, human));
    }

    /// <summary><see cref="Publish"/>'s rule, on any world key and builder (the offline check drives it without a world).</summary>
    public static SrNetView Pick(object world, long t, Func<long, SrNetView> build)
    {
        int changes = Volatile.Read(ref s_changes);
        bool same = s_pubView is not null && ReferenceEquals(world, s_pubWorld) && t >= s_pubBuildTick;
        if (same)
        {
            bool dirty = changes != s_pubChanges;
            if (dirty ? t - s_pubBuildTick < MinRebuildTicks : t - s_pubBuildTick < CheckTicks) return s_pubView!;
        }
        var last = s_pubView;
        var built = build(last is not null && same ? last.Tick : t);
        s_pubWorld = world;
        s_pubBuildTick = t;
        s_pubChanges = changes;
        if (same && last is not null && Encode(built).AsSpan().SequenceEqual(Encode(last)))
        {
            BuildsKept++;
            return last;
        }
        var view = built.Tick == t ? built : new SrNetView(t, [.. built.Entries]);
        s_pubView = view;
        ViewsPublished++;
        return view;
    }

    /// <summary>For the offline check: forget the last published view.</summary>
    public static void ResetPublishForCheck()
    {
        s_pubView = null;
        s_pubWorld = null;
        s_pubChanges = -1;
        ViewsPublished = BuildsKept = 0;
    }

    /// <summary>The multiplayer line of `sr status`.</summary>
    public static string NetState => s_netState + (ViewsPublished > 0 ? $"; {ViewsPublished} records views sent, {BuildsKept} rebuilds unchanged" : "");

    static string s_netState = "not set up";

    /// <summary>Every tracked character of a human faction with a record, by name, at most <see cref="MaxEntries"/>.</summary>
    public static SrNetView Build(World world, long tick, Func<int, bool> human)
    {
        var list = new List<SrNetEntry>();
        lock (SrSystem.Lock)
        {
            foreach (ulong key in SrSystem.Core.TrackedIds())
            {
                if (list.Count >= MaxEntries) break;
                if (SrBridge.Cold(world, SrBridge.IdOf(key)) is not { } c) continue;
                if (!c.IsPlayer && !SafeHuman(human, c.Faction)) continue;
                if (SrSystem.Core.Find(key) is not { } s) continue;
                list.Add(new SrNetEntry(key, c.Faction, Cap(c.Name, NameCap), global::Meitou.Simulation.Factions.SquadRegistry.IsAnimal(c),
                    SrSave.CommandOf(c.Stats)?.PostNumber ?? 0, s.Clone()));
            }
        }
        list.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
        return new SrNetView(tick, [.. list]);
    }

    static bool SafeHuman(Func<int, bool> human, int faction)
    {
        try { return human(faction); }
        catch { return false; }
    }

    #endregion

    #region The replica's side

    static volatile SrNetView? s_view;
    static volatile HashSet<int> s_mine = [];
    static object? s_lastSnapshot;
    static readonly Stopwatch s_readClock = Stopwatch.StartNew();
    static double s_nextRead;
    static Type? s_sessionType, s_snapshotType;
    static PropertyInfo? s_currentSnapshot, s_extras;
    static long s_viewsSeen;

    /// <summary>The newest records view the server sent (null: none yet, or not joined).</summary>
    public static SrNetView? View => s_view;

    /// <summary>For the offline check: a view and the replica's own factions as if the server had sent them.</summary>
    public static void SetReplicaForCheck(SrNetView? view, IEnumerable<int> mine)
    {
        s_view = view;
        s_mine = [.. mine];
        s_squadFor = null;
    }

    /// <summary>A joined frame: at most 4 times a second, the newest view and the replica's own factions from the session's snapshot.</summary>
    static partial void FrameJoined(object session)
    {
        double now = s_readClock.Elapsed.TotalSeconds;
        if (now < s_nextRead) return;
        s_nextRead = now + 0.25;
        var t = session.GetType();
        if (t != s_sessionType)
        {
            s_sessionType = t;
            s_currentSnapshot = t.GetProperty("CurrentSnapshot", BindingFlags.Public | BindingFlags.Instance);
        }
        var snap = s_currentSnapshot?.GetValue(session);
        if (snap is null || ReferenceEquals(snap, s_lastSnapshot)) return;
        s_lastSnapshot = snap;
        var st = snap.GetType();
        if (st != s_snapshotType)
        {
            s_snapshotType = st;
            s_extras = st.GetProperty("Extras", BindingFlags.Public | BindingFlags.Instance);
        }
        if (s_extras?.GetValue(snap) is System.Collections.IEnumerable extras)
        {
            foreach (var e in extras)
            {
                if (e is not SrNetView v) continue;
                if (!ReferenceEquals(v, s_view))
                {
                    if (s_view is null) SrLog.Line($"multiplayer: the server's records arrived ({v.Entries.Count} characters)");
                    s_view = v;
                    s_viewsSeen++;
                }
                break;
            }
        }
        if (snap is WorldSnapshot ws)
        {
            var mine = new HashSet<int>();
            foreach (var c in ws.Characters)
                if (c.IsPlayer && c.Faction >= 0) mine.Add(c.Faction);
            if (mine.Count > 0 && !mine.SetEquals(s_mine)) s_mine = mine;
        }
    }

    /// <summary>Not joined: the replica's view goes.</summary>
    static partial void FrameLocal()
    {
        if (s_view is null && s_lastSnapshot is null) return;
        s_view = null;
        s_lastSnapshot = null;
        s_mine = [];
        s_squadFor = null;
    }

    static SrNetView? s_squadFor;
    static HashSet<int>? s_squadMine;
    static List<SrWindow.Person> s_squad = [];

    /// <summary>The replica's squad for the window: the view's characters of the replica's own factions, by name.</summary>
    public static List<SrWindow.Person> ReplicaSquad()
    {
        var v = s_view;
        var mine = s_mine;
        if (v is null || mine.Count == 0) return [];
        if (ReferenceEquals(v, s_squadFor) && ReferenceEquals(mine, s_squadMine)) return s_squad;
        var list = new List<SrWindow.Person>();
        foreach (var e in v.Entries)
            if (mine.Contains(e.Faction))
                list.Add(new SrWindow.Person { Key = e.Key, Name = e.Name, S = e.Stats, Animal = e.Animal, Post = e.Post });
        s_squad = list;
        s_squadFor = v;
        s_squadMine = mine;
        return list;
    }

    /// <summary>A character's record in the replica's view (a copy), or null.</summary>
    public static Stats? ReplicaStats(ulong key)
    {
        if (s_view is not { } v) return null;
        foreach (var e in v.Entries)
            if (e.Key == key) return e.Stats.Clone();
        return null;
    }

    #endregion

    #region Loading the net shim

    /// <summary>The second assembly's simple name (PZAServiceRecord.Net.dll at the mod folder's root).</summary>
    public const string ShimName = "PZAServiceRecord.Net";

    /// <summary>This Meitou has the networked mod API (ModContext.RegisterSnapshotExtra, the 0.27.1 nightlies).</summary>
    public static bool HasNetApi(Type contextType) => contextType.GetMethod("RegisterSnapshotExtra") is not null;

    /// <summary>The shim from the mod's own load context (Meitou resolves any name.dll in the mod folder).</summary>
    public static Assembly LoadShim()
    {
        var alc = AssemblyLoadContext.GetLoadContext(typeof(SrNet).Assembly) ?? AssemblyLoadContext.Default;
        return alc.LoadFromAssemblyName(new AssemblyName(ShimName));
    }

    /// <summary>
    /// Initialize's step: on a Meitou with the networked API, the shim registers the records extra and its source; on any other, one line and
    /// nothing else (the shim is never touched). Never throws.
    /// </summary>
    public static void Install(object context)
    {
        if (!HasNetApi(context.GetType()))
        {
            SrLog.Line($"multiplayer: this Meitou has no networked mod API (RegisterSnapshotExtra, Meitou 0.27.1+); {ShimName}.dll not loaded, records stay single player");
            s_netState = "no networked mod API on this Meitou (0.27.1+ needed)";
            return;
        }
        try
        {
            var hook = LoadShim().GetType("PZA.ServiceRecord.Meitou.Net.Hook", throwOnError: true)!;
            var line = hook.GetMethod("Register", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, [context]) as string;
            SrLog.Line("multiplayer: " + (line ?? "registered"));
            s_netState = "records extra and admin command registered";
        }
        catch (Exception e)
        {
            var x = e is TargetInvocationException { InnerException: { } inner } ? inner : e;
            SrLog.Line($"multiplayer: {ShimName}.dll did not load ({x.GetType().Name}: {x.Message}); joined players see no records");
            s_netState = $"{ShimName}.dll did not load";
        }
    }

    #endregion
}
