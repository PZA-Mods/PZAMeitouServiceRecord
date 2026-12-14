// PZA's Service Record for Meitou: the net shim. Author: PZA. Licence: GPLv3 or later.
// Built against a Meitou with the networked mod API (the 0.27.1 nightlies); loaded by the main assembly (SrNet.Install) only there.
//   Hook.Register   the records extra 'pza.servicerecord:records' (RecordsCodec), its source system (RecordsSource) and the admin command
//                   'pza.servicerecord:admin' (PzaAdminCommand, AdminCodec, Admins.Allow)
//   RecordsSource   ISnapshotSource: on a server's world, the records view (SrNet.Publish) with each snapshot; nothing in single player.
//                   Its inputs phase runs the admin commands the world took (SrAdmin.Execute) and answers the sender (World.Post).
//   RecordsCodec    ISnapshotExtraCodec: SrNet.Write / SrNet.Read
//   Admins.Allow    a command from another machine is taken only from a seat whose verified identity (PlayerSeat.PlayerId) is in
//                   pza-admins.txt in Meitou's data folder\multiplayer (SrAdmin.IsAdmin); a refusal is logged and the sender told
// Everything else (the view, its bytes, the replica's reading) is in the main assembly, which every Meitou version loads.
using Meitou.Content;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Network;

namespace PZA.ServiceRecord.Meitou.Net;

public static class Hook
{
    /// <summary>The extra's name within the mod (known everywhere as pza.servicerecord:records).</summary>
    public const string ExtraName = "records";

    /// <summary>Registers the extra and its source; the line Initialize logs.</summary>
    /// <summary>The admin command's name within the mod (pza.servicerecord:admin).</summary>
    public const string CommandName = "admin";

    public static string Register(ModContext context)
    {
        context.RegisterSnapshotExtra(ExtraName, new RecordsCodec());
        context.RegisterCommand<PzaAdminCommand>(CommandName, new AdminCodec(), Admins.Allow);
        context.AddSystem("pza.servicerecord.net", _ => new RecordsSource(), SystemAnchor.End);
        PZA.ServiceRecord.Meitou.SrAdmin.AdminListPath = DataFolder.Folder("multiplayer", "pza-admins.txt");
        PZA.ServiceRecord.Meitou.SrAdmin.MakeCommand = (key, args, tick) => new PzaAdminCommand { Tick = tick, Key = key, Args = args };
        return $"records go to joined players as the snapshot extra '{context.Id}:{ExtraName}'; admin command '{context.Id}:{CommandName}' " +
               $"from seats in {PZA.ServiceRecord.Meitou.SrAdmin.AdminListPath} ({typeof(Hook).Assembly.GetName().Name}.dll)";
    }
}

/// <summary>An `sr` admin subcommand a joined player sends to the server: the mod key ("sr") and the words after it.</summary>
public sealed record PzaAdminCommand : SimCommand
{
    public string Key { get; init; } = "";
    public string Args { get; init; } = "";
}

/// <summary>The admin command's bytes: a format byte, the key and the words (each capped).</summary>
public sealed class AdminCodec : ICommandCodec<PzaAdminCommand>
{
    const byte Format = 1;
    const int Cap = 200;

    public void Write(BinaryWriter writer, PzaAdminCommand command)
    {
        writer.Write(Format);
        writer.Write(Trim(command.Key, 16));
        writer.Write(Trim(command.Args, Cap));
    }

    public PzaAdminCommand Read(BinaryReader reader, long tick)
    {
        byte f = reader.ReadByte();
        if (f != Format) throw new InvalidDataException($"admin command format {f}, this build reads {Format}");
        return new PzaAdminCommand { Tick = tick, Key = Trim(reader.ReadString(), 16), Args = Trim(reader.ReadString(), Cap) };
    }

    static string Trim(string? s, int cap) => s is null ? "" : s.Length <= cap ? s : s[..cap];
}

/// <summary>Who may send an admin command from another machine.</summary>
public static class Admins
{
    /// <summary>The server's check (between ticks or in the inputs phase): seat 0 (the world itself) or a seat on pza-admins.txt.</summary>
    public static bool Allow(World world, PzaAdminCommand command)
    {
        if (world.Players.SeatOf(command) is not { } seat) return false;
        if (seat.Id == 0) return true;
        if (command.Key == PZA.ServiceRecord.Meitou.SrAdmin.Key && PZA.ServiceRecord.Meitou.SrAdmin.IsAdmin(seat.PlayerId)) return true;
        PZA.ServiceRecord.Meitou.SrAdmin.Refused(command.Args, seat.PlayerId is { Length: > 0 } id ? id : "seat " + seat.Id);
        try { world.Post(command, PZA.ServiceRecord.Meitou.SrAdmin.RefusedText); }
        catch { /* the answer is a courtesy; the refusal stands */ }
        return false;
    }
}

/// <summary>The records view with each snapshot of a server's world (players are replicas of it).</summary>
public sealed class RecordsSource : ISnapshotSource
{
    /// <summary>The admin commands due this tick (taken by Admins.Allow, or queued on this machine): run, logged, answered.</summary>
    public void Inputs(World world, IReadOnlyList<SimCommand> commands)
    {
        foreach (var c in commands)
        {
            if (c is not PzaAdminCommand a || a.Key != PZA.ServiceRecord.Meitou.SrAdmin.Key) continue;
            var seat = world.Players.SeatOf(a);
            string who = seat is null || seat.Id == 0 ? (world.Settings.Server is null ? "single player" : "server")
                : seat.PlayerId is { Length: > 0 } id ? id : "seat " + seat.Id;
            string result = PZA.ServiceRecord.Meitou.SrAdmin.Execute(world, a.Args, who);
            try { world.Post(a, $"{a.Key} {a.Args}: {result}"); }
            catch { /* logged above */ }
        }
    }

    public object? Publish(World world)
    {
        if (world.Settings.Server is null) return null;   // single player: the window reads the records directly, nothing crosses
        return PZA.ServiceRecord.Meitou.SrNet.Publish(world, faction => IsSeatFaction(world, faction));
    }

    /// <summary>A faction any seat (player) plays.</summary>
    static bool IsSeatFaction(World world, int faction)
    {
        foreach (var seat in world.Players.Seats)
            if (seat.Faction is { } f && f.Index == faction) return true;
        return false;
    }
}

/// <summary>The view's bytes, both ways.</summary>
public sealed class RecordsCodec : ISnapshotExtraCodec<PZA.ServiceRecord.Meitou.SrNetView>
{
    public void Write(BinaryWriter writer, PZA.ServiceRecord.Meitou.SrNetView extra) => PZA.ServiceRecord.Meitou.SrNet.Write(writer, extra);

    public PZA.ServiceRecord.Meitou.SrNetView Read(BinaryReader reader) => PZA.ServiceRecord.Meitou.SrNet.Read(reader);
}
