using System.Reflection;
using Avalonia.Threading;
using Keen.Game2.Client.UI.TerminalScreen.ControlPanel;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Movement;
using Keen.VRage.DCS.Components;
using Keen.VRage.DCS.Scenes;
using Keen.VRage.Multiplayer.SecureIds;
using GreensUtil;
using SE2Core;
using GGrid = GreensUtil.Grid;
using GThruster = GreensUtil.Thruster;

namespace GimmeThrust.Game;

/// <summary>
/// Terminal Control Panel: when the selection holds thrusters, append their max thrust to the
/// block description (ControlPanelViewModel.DetailsInfo.Description, shown under the block name).
///
/// - UI thread (UpdateBlockDetailsInfo postfix): rated max thrust straight from the block
///   definitions on the client (works everywhere, also as a multiplayer client).
/// - Server thread (Scene.Tick postfix, single player): what each thruster can give right now
///   (power/fuel, on/off, thrust-class efficiency at the grid's air density / water), re-read
///   about once a second while the selection is shown, then posted back to the UI thread.
///   greensutil does the finding and reading: TerminalIds (terminal id -> block), Thruster (thrust,
///   working, efficiency) and Grid (air density, water), with Lookup's 5-try id rule.
///
/// The two threads share one "Request" (the current selection) through the Gate lock:
///   UI thread      writes a new Request whenever the player changes the selection.
///   server thread  reads it about once a second, computes live values, and posts the new text
///                  back to the UI thread (Avalonia UI may only be changed on its own thread).
/// </summary>
internal static class ThrustGame
{
    // Private game fields, looked up by name in Hooks.Declare() (reflection, because they aren't public).
    public static FieldInfo? InspectedBlocksField;
    public static FieldInfo? TerminalScreenField;   // optional: SessionInGameUISessionComponent._terminalScreen

    // This plugin's log as a greensutil PluginLog (the same file SE2Core's Log writes to), for Lookup.
    private static PluginLog PLog => PluginLog.For("GimmeThrust");

    /// <summary>Everything about one Control Panel selection that both threads need.</summary>
    private sealed class Request
    {
        public required ControlPanelViewModel Vm;
        public required List<EntityId> Ids;
        public required List<ThrusterReading> Rated;   // one per thruster, client-side rated values
        public required int SelectedBlocks;
        public required BlockDetailsInfo Base;          // the game's own info, before our text
        public BlockDetailsInfo? Shown;                 // what we last put on the VM
        public string? LastText;
        public DateTime Created = DateTime.UtcNow;
        // Server thread only: one id lookup per selected thruster (retried once a second, up to 5
        // times, every failure logged; greensutil's Lookup), and the grids they sit on.
        public Lookup<GThruster>[]? Finds;
        public Dictionary<Entity, GGrid?>? Grids;
    }

    private static readonly object Gate = new();
    private static Request? _current;      // written on the UI thread, read on the server thread
    private static bool _pending;          // new request not yet evaluated on the server
    private static int _serverTicks;       // server ticks since the last live read (60 ticks ~ 1 second)
    private static bool _loggedUi, _loggedServer;   // log the first hit of each path once, for debugging

    // ---------------- UI thread ----------------

    /// <summary>
    /// UI thread, right after the game rebuilt the Control Panel's block details (the selection
    /// changed). Collects the selected thrusters, shows their rated thrust at once, and leaves a
    /// Request for the server thread to add live values to.
    /// </summary>
    public static void OnDetailsInfoUpdated(ControlPanelViewModel vm)
    {
        // The game's own details (title, description, icon) for the selection.
        var info = vm.DetailsInfo;
        if (info == null || InspectedBlocksField?.GetValue(vm) is not List<ControlPanelEntityViewModel> blocks || blocks.Count == 0)
        {
            Clear(vm);
            return;
        }

        // Keep only the selected blocks that are thrusters: a block is a thruster when its
        // composite definition contains a ThrusterDefinition. The definition holds the rated thrust.
        var ids = new List<EntityId>();
        var rated = new List<ThrusterReading>();
        foreach (var b in blocks)
        {
            var def = b.Model?.Composite?.Definitions.OfType<ThrusterDefinition>().FirstOrDefault();
            if (def == null)
                continue;
            ids.Add(b.Model!.EntityId);
            rated.Add(new ThrusterReading { RatedN = def.ThrustPower, ThrustClass = def.ThrustClass.ToString() ?? "", Enabled = true, Powered = true, Efficiency = 1f });
        }
        if (rated.Count == 0)
        {
            Clear(vm);
            return;
        }

        // Show the rated values straight away, then hand the selection to the server thread.
        var req = new Request { Vm = vm, Ids = ids, Rated = rated, SelectedBlocks = blocks.Count, Base = info };
        Apply(req, ThrustText.Format(rated, blocks.Count));
        lock (Gate)
        {
            _current = req;
            _pending = true;
        }
        if (!_loggedUi)
        {
            _loggedUi = true;
            Log.Write($"Terminal hook fired: {rated.Count} thruster(s) selected, rated {ThrustText.Force(rated.Sum(r => r.RatedN))}.");
        }
    }

    /// <summary>The selection has no thrusters: stop live updates for this panel.</summary>
    private static void Clear(ControlPanelViewModel vm)
    {
        lock (Gate)
        {
            if (_current != null && ReferenceEquals(_current.Vm, vm))
                _current = null;
        }
    }

    /// <summary>UI thread. Puts base description + our text on the VM.</summary>
    private static void Apply(Request req, string text)
    {
        // Same text as last time: don't touch the UI (avoids needless redraws every second).
        if (req.LastText == text && req.Shown != null)
            return;
        // Build a new details object rather than editing the game's: setting DetailsInfo is what
        // makes the panel redraw, and keeping req.Base untouched lets us rebuild from it later.
        var desc = req.Base.Description;
        var full = string.IsNullOrEmpty(desc) ? text : desc + "\n\n" + text;
        var info = new BlockDetailsInfo(req.Base.Title, full, req.Base.Icon);
        req.Shown = info;
        req.LastText = text;
        req.Vm.DetailsInfo = info;
    }

    // ---------------- server thread ----------------

    /// <summary>Scene.Tick postfix, every scene. Works only on the in-process server scene.</summary>
    public static void OnSceneTick(Scene scene)
    {
        // Only the in-process server (single player, or hosting) has the live thruster state.
        // As a multiplayer guest Greens.Server is null and nothing happens here.
        var server = Greens.Server;
        if (server == null || !ReferenceEquals(scene, server.Scene))
            return;

        Request? req;
        lock (Gate)
        {
            req = _current;
            if (req == null)
                return;
            bool due = _pending || ++_serverTicks >= 60;   // new selection: now; else ~1 s
            if (!due)
                return;
            _pending = false;
            _serverTicks = 0;
        }
        if (TerminalScreenField == null && DateTime.UtcNow - req.Created > TimeSpan.FromMinutes(15))
        {
            Clear(req.Vm);   // terminal probably closed long ago; stop polling
            return;
        }

        if (req.Finds == null)
        {
            // One lookup per selected thruster: the UI's terminal id -> the server's block entity.
            // Each is tried on this tick and, while it fails, once a second after (up to 5 tries).
            req.Finds = new Lookup<GThruster>[req.Ids.Count];
            for (int i = 0; i < req.Ids.Count; i++)
                req.Finds[i] = new Lookup<GThruster>($"selected thruster {i + 1} of {req.Ids.Count}", PLog);
            req.Grids = new Dictionary<Entity, GGrid?>();
        }

        // Read every selected thruster's live state.
        var readings = new List<ThrusterReading>(req.Ids.Count);
        for (int i = 0; i < req.Ids.Count; i++)
        {
            var r = req.Rated[i];
            var id = req.Ids[i];
            var find = req.Finds[i];
            var thruster = find.Try(() => FindThruster(server, id));
            if (thruster == null)
            {
                readings.Add(r);   // not found (yet): AvailableN stays null -> only rated shown
                continue;
            }
            try
            {
                if (!thruster.IsLoaded)
                    throw new InvalidOperationException("the block is no longer loaded");
                thruster.Refresh();
                readings.Add(Read(thruster, r, GridOf(req, thruster)));
            }
            catch (Exception ex)
            {
                // Block removed or grid closed since the selection: look it up again from scratch
                // (the lookup logs each failed try and gives up after 5).
                Log.Write($"Selected thruster {i + 1} of {req.Ids.Count} couldn't be read ({ex.GetType().Name}: {ex.Message}); looking it up again.");
                find.Reset();
                readings.Add(r);
            }
        }

        if (!_loggedServer)
        {
            _loggedServer = true;
            Log.Write($"Server read: {string.Join("; ", readings.Select(x => $"{x.ThrustClass} rated {ThrustText.Force(x.RatedN)} now {(x.AvailableN.HasValue ? ThrustText.Force(x.AvailableN.Value) : "?")} eff {x.Efficiency:0.00} on={x.Enabled} powered={x.Powered}"))}");
        }

        // Build the text here, then switch to the UI thread to show it.
        var text = ThrustText.Format(readings, req.SelectedBlocks);
        Dispatcher.UIThread.Post(() => Hooks.Terminal.Run(() =>
        {
            // Only update if the panel still shows what we put there (selection unchanged).
            if (!ReferenceEquals(req.Vm.DetailsInfo, req.Shown))
            {
                lock (Gate)
                {
                    if (ReferenceEquals(_current, req))
                        _current = null;
                }
                return;
            }
            Apply(req, text);
        }));
    }

    /// <summary>Server thread: one id lookup try for a selected thruster (terminal id -> block -> thruster).</summary>
    private static (GThruster? Found, string Why) FindThruster(Keen.VRage.Core.Game.Systems.Session server, EntityId id)
    {
        var entity = TerminalIds.ToEntity(server, id, out var why);
        if (entity == null)
            return (null, why);
        var thruster = GThruster.FromEntity(entity, out why);
        return (thruster, why);
    }

    /// <summary>Server thread: the greensutil Grid a thruster sits on, made once per grid per selection
    /// (making a Grid reads all its blocks). Null if the thruster isn't on a grid.</summary>
    private static GGrid? GridOf(Request req, GThruster thruster)
    {
        var gridEntity = thruster.GridEntity;
        if (gridEntity == null)
            return null;
        if (!req.Grids!.TryGetValue(gridEntity, out var grid))
        {
            grid = GGrid.FromEntity(gridEntity, out var why);
            if (grid == null)
                Log.Write($"Couldn't read the grid of a selected thruster ({why}); counting it as in space and dry.");
            req.Grids[gridEntity] = grid;
        }
        return grid;
    }

    /// <summary>
    /// Server thread. Fills in one thruster's live values:
    ///   available = (working ? current max thrust : 0) x efficiency of its thrust class here.
    /// "Current max thrust" is already 0 when the block has no power or fuel. Air density and water
    /// depth come from the thruster's grid; they decide the efficiency.
    /// </summary>
    internal static ThrusterReading Read(GThruster thruster, ThrusterReading r, GGrid? grid)
    {
        r.RatedN = thruster.RatedN;
        r.ThrustClass = thruster.ThrustClass;
        r.Enabled = thruster.Working;
        r.Powered = thruster.Powered;
        float density = grid?.AirDensity ?? 0f;
        float water = grid?.WaterSubmersion ?? 0f;
        // The game's own formula, so we match what the ship actually gets.
        r.Efficiency = thruster.Efficiency(density, water);
        r.AvailableN = thruster.AvailableN(density, water);
        return r;
    }

    /// <summary>Engine thread, 1 Hz: stop live refresh once the terminal is closed.</summary>
    public static void CheckTerminalOpen(Keen.VRage.Core.Game.Systems.Session client)
    {
        if (TerminalScreenField == null)
            return;
        // Find the in-game UI component; its private _terminalScreen is null while the terminal is closed.
        foreach (var sc in client.SessionComponents.Components)
        {
            if (sc.GetType().Name != "SessionInGameUISessionComponent")
                continue;
            if (TerminalScreenField.GetValue(sc) == null)
                Reset();
            return;
        }
    }

    /// <summary>Forget the current selection (terminal closed or world unloaded).</summary>
    public static void Reset()
    {
        lock (Gate)
        {
            _current = null;
            _pending = false;
        }
    }
}
