// PZA's Service Record for Meitou. Author: PZA. Licence: GPLv3 or later.
// Optional Meitou 0.30.1+ Overview window toolbar button (MeitouUiApi.AddOverviewTabButton), bound by reflection so the mod keeps its
// gameVersion >=0.20.1 compatibility while adding a native "Service Record" button on the Squads and Faction Overview tabs on 0.30.1+.
using System.Linq.Expressions;
using System.Reflection;
using Meitou.Modding;

namespace PZA.ServiceRecord.Meitou;

public static class SrOverviewButton
{
    public static string Install(ModContext context)
    {
        try
        {
            object? ui = context.GetType().GetProperty("MeitouUi", BindingFlags.Public | BindingFlags.Instance)?.GetValue(context);
            if (ui is null) return "overview button: Meitou 0.30.1+ MeitouUi not present (Shift+R still works)";

            var add = ui.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .FirstOrDefault(m => m.Name == "AddOverviewTabButton" && m.GetParameters().Length == 8);
            if (add is null) return "overview button: Meitou 0.30.1+ AddOverviewTabButton not present (Shift+R still works)";

            var ps = add.GetParameters();
            Type tabType = ps[0].ParameterType;
            Type isActiveType = ps[3].ParameterType;   // Func<MeitouHudContext, bool>
            Type onClickType = ps[4].ParameterType;    // Action<MeitouHudContext>
            Type ctxType = onClickType.GetGenericArguments()[0];

            var pActive = Expression.Parameter(ctxType, "ctx");
            var isActiveDel = Expression.Lambda(isActiveType,
                Expression.Call(typeof(SrOverviewButton).GetMethod(nameof(IsWindowOpen), BindingFlags.NonPublic | BindingFlags.Static)!),
                pActive).Compile();

            var pClick = Expression.Parameter(ctxType, "ctx");
            var onClickDel = Expression.Lambda(onClickType,
                Expression.Call(typeof(SrOverviewButton).GetMethod(nameof(ToggleWindow), BindingFlags.NonPublic | BindingFlags.Static)!),
                pClick).Compile();

            int added = 0;
            foreach (var (tabName, id) in new[] { ("Squads", "pza.servicerecord.squads"), ("Faction", "pza.servicerecord.faction") })
            {
                if (!Enum.IsDefined(tabType, tabName)) continue;
                object tab = Enum.Parse(tabType, tabName);
                add.Invoke(ui, [tab, id, "Service Record", isActiveDel, onClickDel, "Open PZA's Service Record (Shift+R)", 20, null]);
                added++;
            }
            return added > 0
                ? $"overview button: registered on {added} Overview tab(s) (Squads, Faction)"
                : "overview button: no matching Overview tab enum values found";
        }
        catch (Exception e)
        {
            return $"overview button: skipped ({e.GetType().Name}: {e.Message})";
        }
    }

    static bool IsWindowOpen() => SrWindow.Window is { IsOpen: true };

    static void ToggleWindow() => SrWindow.Hotkey();
}
