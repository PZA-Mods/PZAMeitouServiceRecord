// PZA's Service Record for Meitou: optional reflection link to PZA's Chronicle (pza.chronicle). Author: PZA. Licence: GPLv3 or later.
// Pushes player fighter biographies (with LastingId when running on Meitou >=0.24) to ChronicleApi v2.
using System.Reflection;
using Meitou.Simulation;

namespace PZA.ServiceRecord.Meitou;

internal static class SrChronicle
{
    private static Type? s_api;
    private static PropertyInfo? s_active;
    private static MethodInfo? s_recordFighter;
    private static PropertyInfo? s_lastingIdProp;
    private static bool s_probed;
    private static bool s_lastingProbed;

    public static void PushSquadBios(World world, ServiceCore core)
    {
        if (!EnsureBound()) return;
        try
        {
            if (s_active?.GetValue(null) is not true) return;
            var table = world.Characters;
            var prev = table.Previous;
            double hours = world.GameHours;

            for (int slot = 0; slot < prev.Length; slot++)
            {
                var c = table.Cold(slot);
                if (c is null || !c.IsPlayer) continue;
                ulong key = SrBridge.Key(table.IdOf(slot));
                var st = core.Find(key) ?? (c.Stats is not null ? SrSave.Of(c.Stats) : null);
                if (st is null || st.Empty) continue;

                long? lastingId = TryReadLastingId(c);
                double merit = SrRanks.Merit(st);
                string rank = SrRanks.Ladder[SrRanks.RankIndex(merit)].Name;
                s_recordFighter!.Invoke(null, [
                    lastingId, c.Name ?? "", "player", true, prev[slot].Alive, hours,
                    st.Kills, st.KosDealt, st.LimbsRemoved, st.Dealt, st.Taken,
                    (double)st.Biggest, st.BiggestOn ?? "", st.Fights, merit, rank
                ]);
            }
        }
        catch
        {
            // Never throw into ServiceRecord's SlowWorld.
        }
    }

    private static long? TryReadLastingId(object characterCold)
    {
        if (!s_lastingProbed)
        {
            s_lastingProbed = true;
            s_lastingIdProp = characterCold.GetType().GetProperty("LastingId", BindingFlags.Public | BindingFlags.Instance);
        }
        if (s_lastingIdProp == null) return null;
        var val = s_lastingIdProp.GetValue(characterCold);
        if (val == null) return null;
        long raw = Convert.ToInt64(val);
        return raw > 0 ? raw : null;
    }

    private static bool EnsureBound()
    {
        if (s_probed) return s_recordFighter != null;
        s_probed = true;
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            var t = asm.GetType("PZA.Chronicle.Meitou.ChronicleApi", throwOnError: false);
            if (t == null) continue;
            s_api = t;
            s_active = t.GetProperty("Active", BindingFlags.Public | BindingFlags.Static);
            s_recordFighter = t.GetMethod("RecordFighterBio", BindingFlags.Public | BindingFlags.Static);
            return s_recordFighter != null;
        }
        return false;
    }
}
