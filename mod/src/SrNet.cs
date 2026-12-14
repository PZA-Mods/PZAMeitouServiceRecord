// PZA's Service Record for Meitou. Author: PZA. Licence: GPLv3 or later.
// Multiplayer (0.1.11). In a joined game (every player of a server, the host included) the world, and so
// every record, lives on the server: no system of this mod ticks on the player's own machine. This file holds the joined-game test:
// the player's session read raw (PlayerInterface.Session: a field before Meitou 0.27.1-nightly.20261212.2, a property after); joined = a session
// that is there and is not a WorldSession. It never throws: a failed read counts as "not joined". One log line per joined game, armed again once
// a WorldSession is back (single player, or the title screen's next local game).
using System.Reflection;
using HarmonyLib;
using Meitou.Game.Host;

namespace PZA.ServiceRecord.Meitou;

public static partial class SrNet
{
    /// <summary>The log line, once per joined game.</summary>
    public const string JoinNote =
        "multiplayer: records are kept by the server; this window shows them when the server sends them (needs Meitou 0.27.1+), otherwise in single player.";

    static bool s_noted;
    static Type? s_boundType;
    static FieldInfo? s_sessionField;
    static PropertyInfo? s_sessionProp;

    /// <summary>For the offline check: replaces <see cref="Joined"/>.</summary>
    public static Func<bool>? JoinedOverride { get; set; }

    /// <summary>The rule: a session that is there and is not a world's own (a replica's ClientSession).</summary>
    public static bool JoinedRule(object? session) => session is not null && session is not WorldSession;

    /// <summary>The player's session object as the member types it; null when there is no player yet or the read fails.</summary>
    public static object? RawSession(object? player)
    {
        if (player is null) return null;
        try
        {
            var t = player.GetType();
            if (t != s_boundType)
            {
                s_boundType = t;
                s_sessionField = AccessTools.Field(t, "Session");
                s_sessionProp = s_sessionField is null ? AccessTools.Property(t, "Session") : null;
            }
            return s_sessionField?.GetValue(player) ?? s_sessionProp?.GetValue(player);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>This machine plays a joined game (a server's replica): no world of its own, so no records of its own.</summary>
    public static bool Joined
    {
        get
        {
            if (JoinedOverride is { } o) return o();
            return JoinedRule(RawSession(PZA.MeitouUi.PzaUi.Player));
        }
    }

    /// <summary>Once a frame (PzaUi.EachFrame): the note once per joined game, armed again when a WorldSession is back.</summary>
    public static void Frame() => FrameFor(PZA.MeitouUi.PzaUi.Player);

    /// <summary><see cref="Frame"/> for <paramref name="player"/> (the offline check passes its own stand-in).</summary>
    public static void FrameFor(object? player)
    {
        try
        {
            var session = RawSession(player);
            if (JoinedRule(session))
            {
                if (!s_noted)
                {
                    s_noted = true;
                    SrLog.Line(JoinNote);
                }
                FrameJoined(session!);
            }
            else
            {
                if (session is WorldSession) s_noted = false;
                FrameLocal();
            }
        }
        catch
        {
            // never the game's frame
        }
    }

    static partial void FrameJoined(object session);

    static partial void FrameLocal();
}
