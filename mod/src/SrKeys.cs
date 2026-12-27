// PZA's Service Record for Meitou. Author: PZA. Licence: GPLv3 or later.
// Shift+R opens / closes the Service Record window, registered via Meitou 0.33.0+ ModContext.AddKeyAction (rebindable in Meitou's Controls page,
// skips typing automatically, and leaves plain R to Meitou).
using Meitou.Game.Host.Input;
using Meitou.Modding;

namespace PZA.ServiceRecord.Meitou;

public static class SrKeys
{
    public static long Fired;

    public static string Register(ModContext context)
    {
        context.AddKeyAction("service-record", "Service Record", _ => OnPressed(), Binding.Of(Key.R).With(KeyModifiers.Shift));
        return "registered AddKeyAction 'service-record' (Shift+R)";
    }

    public static void OnPressed()
    {
        if (!SrSystem.Active || PZA.MeitouUi.PzaUi.Typing) return;
        Fired++;
        SrWindow.Hotkey();
    }
}
