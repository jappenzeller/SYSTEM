using System.Numerics;
using SpacetimeDB;
using SpacetimeDB.Types;

namespace SystemBots;

/// <summary>
/// Slice 3b bot behavior. Chooses the starting crystal if the bot has none, walks to the
/// nearest resting source with a sample of its color, calls start_mining within
/// <see cref="StartRange"/>, stays put while the session exists, and picks the next source
/// when it ends. When the inventory is full, <see cref="Storer"/> stores it (slice 4). The server does all the mining; the bot
/// only reads the rows.
/// </summary>
public sealed class Miner
{
    /// <summary>The bot asks to start within this distance; the server allows 20.</summary>
    public const float StartRange = 15f;
    public const uint InventoryCap = 300;
    /// <summary>TestWalkAway: seconds into a session before walking away.</summary>
    const double WalkAwayAfter = 6.0;

    readonly DbConnection _conn;
    readonly Identity _me;
    readonly BotConfig _config;
    readonly Action<string> _log;
    readonly float _crystal;
    readonly string _colorName;

    bool _crystalRequested;
    ulong? _target;
    bool _startPending;
    double _startSentAt;
    MiningSession? _session;
    double _sessionSeenAt;
    bool _idleLogged;
    readonly Dictionary<ulong, double> _skip = new();
    readonly Storer _storer;

    /// <summary>True while a travel is in flight: the bot must not send its old position.</summary>
    public bool HoldPosition { get; private set; }
    bool _traveled;
    bool _travelPending;
    bool _travelFailTestsDone;
    bool _travelPlacePending;
    string _worldKey = "";

    public Miner(DbConnection conn, Identity me, BotConfig config, Action<string> log)
    {
        _conn = conn;
        _me = me;
        _config = config;
        _log = log;
        _colorName = config.ResolvedCrystalColor;
        _crystal = Frequencies.Parse(_colorName)
            ?? throw new ArgumentException($"CrystalColor '{_colorName}' is not a base color");
        _storer = new Storer(conn, me, config, log, _crystal);
        conn.Reducers.OnTravel += (ctx, spireId) =>
        {
            if (ctx.Event.CallerIdentity != _me) return;
            if (ctx.Event.Status is Status.Failed(var r))
            {
                _log($"travel({SpireName(spireId)}) failed: {r}");
                if (_travelPending) { _travelPending = false; HoldPosition = false; }
            }
            else _log($"travel({SpireName(spireId)}) committed.");
        };

        conn.Reducers.OnChooseStartingCrystal += (ctx, f) =>
        {
            if (ctx.Event.CallerIdentity != _me) return;
            _log(ctx.Event.Status is Status.Failed(var r)
                ? $"choose_starting_crystal({Frequencies.Name(f)}) failed: {r}"
                : $"choose_starting_crystal({Frequencies.Name(f)}) committed.");
        };
        conn.Reducers.OnStartMining += (ctx, id) =>
        {
            if (ctx.Event.CallerIdentity != _me) return;
            _startPending = false;
            if (ctx.Event.Status is Status.Failed(var r))
            {
                _log($"start_mining({id}) failed: {r}");
                _skip[id] = Now + 20;
                _target = null;
            }
        };
        conn.Db.Inventory.OnUpdate += (_, oldRow, newRow) =>
        {
            if (newRow.Owner != _me) return;
            if (newRow.TotalPackets > oldRow.TotalPackets)
            {
                var landed = newRow.TotalPackets - oldRow.TotalPackets;
                _log($"Arrival +{landed}: inventory {newRow.TotalPackets} + {newRow.ReservedPackets} reserved ({Frequencies.Describe(newRow.Composition)}).");
            }
        };
        conn.Db.PacketFlight.OnInsert += (_, f) =>
        {
            if (f.Owner == _me)
                _log($"Flight {f.FlightId} departed from source {f.SourceId}: {Frequencies.Describe(f.Composition)}.");
        };
    }

    static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();
    static double Now => Clock.Elapsed.TotalSeconds;

    /// <summary>Call every frame once the bot's player row exists.</summary>
    public void Update(SphereWalker walker, float dt)
    {
        var crystals = _conn.Db.Crystal.Owner.Filter(_me).ToList();
        if (crystals.Count == 0)
        {
            if (!_crystalRequested)
            {
                _crystalRequested = true;
                if (_config.TestCrystalChecks)
                {
                    _log("TestCrystalChecks: calling choose_starting_crystal(0.5), expecting \"not one of the six base colors\".");
                    _conn.Reducers.ChooseStartingCrystal(0.5f);
                }
                _log($"No crystal; calling choose_starting_crystal({_colorName}).");
                _conn.Reducers.ChooseStartingCrystal(_crystal);
                if (_config.TestCrystalChecks)
                {
                    _log("TestCrystalChecks: calling it again, expecting \"already have a starting crystal\".");
                    _conn.Reducers.ChooseStartingCrystal(_crystal);
                }
            }
            return;
        }
        if (!_crystalRequested)
        {
            _crystalRequested = true;
            _log($"Crystal: {string.Join(", ", crystals.Select(c => Frequencies.Name(c.Frequency)))}.");
        }

        // World changes (travel): reset the walker to the new row position.
        if (_conn.Db.Player.Identity.Find(_me) is Player me)
        {
            var key = $"{me.World.X},{me.World.Y},{me.World.Z}";
            if (_worldKey.Length > 0 && key != _worldKey)
            {
                walker.Teleport(new Vector3(me.Position.X, me.Position.Y, me.Position.Z));
                var w = BotWorld.Current(_conn, _me);
                var arrival = Vector3.Distance(walker.Position, new Vector3(me.Position.X, me.Position.Y, me.Position.Z));
                _log($"Arrived on {BotWorld.Name(w)} at ({me.Position.X:F1}, {me.Position.Y:F1}, {me.Position.Z:F1}), radius {walker.Position.Length():F1}; nearest tunnel {NearestTunnelText(walker.Position)}. Session: {(_conn.Db.MiningSession.Miner.Find(_me) is null ? "none" : "still open")}. Inventory {InventoryText()}.");
                _target = null;
                if (_travelPending) { _travelPending = false; _traveled = true; HoldPosition = false; }
            }
            _worldKey = key;
        }
        if (HoldPosition) return;

        if (_config.TestTravel && !_traveled && TestTravelStep(walker, dt)) return;

        // Session start and end.
        var session = _conn.Db.MiningSession.Miner.Find(_me);
        if (session is not null && _session is null)
        {
            _sessionSeenAt = Now;
            _log($"Session {session.SessionId} started on source {session.SourceId}.");
        }
        else if (session is null && _session is not null)
        {
            _log($"Session {_session.SessionId} on source {_session.SourceId} ended: {GuessReason(_session, walker)}. Inventory {InventoryText()}.");
            _target = null;
        }
        _session = session;

        if (session is not null)
        {
            if (_config.TestWalkAway && Now - _sessionSeenAt > WalkAwayAfter
                && _conn.Db.Source.SourceId.Find(session.SourceId) is Source s)
            {
                walker.StepAway(Pos(s.ToPosition), _config.WalkSpeed, dt);
            }
            return; // stay put while mining
        }

        var inv = _conn.Db.Inventory.Owner.Find(_me);
        if (inv is not null && (inv.TotalPackets + inv.ReservedPackets >= InventoryCap || _storer.WantsStoreNow(inv) || _storer.Busy))
        {
            // Store (slice 5b: a stream), then mine again.
            if (_storer.Update(walker, dt, inv)) return;
            if (!_idleLogged) _log($"Inventory full ({InventoryText()}); idling.");
            _idleLogged = true;
            return;
        }
        _idleLogged = false;

        if (_startPending && Now - _startSentAt < 5) return;
        _startPending = false;

        var target = _target is ulong id ? _conn.Db.Source.SourceId.Find(id) : null;
        if (target is null || target.WorldId != _worldId || target.State != SourceState.Resting || !Matches(target))
        {
            target = PickSource(walker.Position);
            _target = target?.SourceId;
            if (target is null) return;
            _log($"Walking to source {target.SourceId} ({Frequencies.Describe(target.Composition)}), {Vector3.Distance(walker.Position, Pos(target.ToPosition)):F1} away.");
        }

        var at = Pos(target.ToPosition);
        if (Vector3.Distance(walker.Position, at) <= StartRange)
        {
            _startPending = true;
            _startSentAt = Now;
            _conn.Reducers.StartMining(target.SourceId);
        }
        else
        {
            walker.StepToward(at, _config.WalkSpeed, dt);
        }
    }

    bool Matches(Source s) => s.Composition.Any(w => w.Count > 0 && Frequencies.SameMode(w.Frequency, _crystal));

    uint _worldId => BotWorld.Current(_conn, _me)?.WorldId ?? 0;

    Source? PickSource(Vector3 me)
    {
        double now = Now;
        return _conn.Db.Source.Iter()
            .Where(s => s.WorldId == _worldId && s.State == SourceState.Resting && Matches(s)
                && !(_skip.TryGetValue(s.SourceId, out var until) && until > now))
            .OrderBy(s => Vector3.Distance(me, Pos(s.ToPosition)))
            .FirstOrDefault();
    }

    string GuessReason(MiningSession ended, SphereWalker walker)
    {
        if (_conn.Db.Source.SourceId.Find(ended.SourceId) is not Source s) return "source gone";
        var inv = _conn.Db.Inventory.Owner.Find(_me);
        if (inv is not null && inv.TotalPackets + inv.ReservedPackets >= InventoryCap) return "inventory full";
        var d = Vector3.Distance(walker.Position, Pos(s.ToPosition));
        if (d > 20) return $"out of range ({d:F1})";
        if (!Matches(s)) return "no matching packets left";
        return "ended by the server";
    }

    string InventoryText()
    {
        var inv = _conn.Db.Inventory.Owner.Find(_me);
        return inv is null ? "(none)" : $"{inv.TotalPackets} + {inv.ReservedPackets} reserved / {InventoryCap}";
    }

    static Vector3 Pos(Vec3 v) => new(v.X, v.Y, v.Z);

    /// <summary>
    /// TestTravel: storage on the home world first, two travels that must fail, then walk to
    /// the nearest Active tunnel and travel. True while this step is in control.
    /// </summary>
    bool TestTravelStep(SphereWalker walker, float dt)
    {
        if (_travelPending) return true;
        if (_conn.Db.StorageDevice.Owner.Find(_me) is null)
        {
            if (!_travelPlacePending)
            {
                _travelPlacePending = true;
                _log("TestTravel: placing storage on the home world first.");
                _conn.Reducers.PlaceStorage();
            }
            return true;
        }
        var world = BotWorld.Current(_conn, _me);
        if (world is null) return true;
        var spires = _conn.Db.Spire.WorldId.Filter(world.WorldId).ToList();
        var active = spires
            .Where(s => _conn.Db.Tunnel.SpireId.Find(s.SpireId) is Tunnel t && t.Status == TunnelStatus.Active && t.ConnectedWorldId is not null)
            .OrderBy(s => Vector3.Distance(walker.Position, BotWorld.Anchor(s)))
            .FirstOrDefault();
        if (active is null) { _log("TestTravel: no Active tunnel on this world."); _traveled = true; return false; }

        if (!_travelFailTestsDone)
        {
            _travelFailTestsDone = true;
            var inactive = spires.FirstOrDefault(s => BotWorld.IsCardinal(s.Direction)
                && _conn.Db.Tunnel.SpireId.Find(s.SpireId) is Tunnel t && t.Status != TunnelStatus.Active);
            var far = Vector3.Distance(walker.Position, BotWorld.Anchor(active));
            if (far > 10f)
            {
                _log($"TestTravel: calling travel({SpireName(active.SpireId)}) from {far:F1} away, expecting 'Stand within 10'.");
                _conn.Reducers.Travel(active.SpireId);
            }
            if (inactive is not null)
            {
                _log($"TestTravel: calling travel({SpireName(inactive.SpireId)}) (tunnel {TunnelText(inactive.SpireId)}), expecting 'not open'.");
                _conn.Reducers.Travel(inactive.SpireId);
            }
            _log($"TestTravel: walking to {SpireName(active.SpireId)}, {far:F0} away. Inventory {InventoryText()}.");
            if (_conn.Db.MiningSession.Miner.Find(_me) is null) return true;
        }
        var anchor = BotWorld.Anchor(active);
        if (Vector3.Distance(walker.Position, anchor) > BotWorld.UseRange)
        {
            walker.StepToward(anchor, _config.WalkSpeed, dt);
            return true;
        }
        _travelPending = true;
        HoldPosition = true;
        _log($"TestTravel: at {Vector3.Distance(walker.Position, anchor):F1} from the point under {SpireName(active.SpireId)}; calling travel. Session: {(_conn.Db.MiningSession.Miner.Find(_me) is null ? "none" : "open")}. Inventory {InventoryText()}.");
        _conn.Reducers.Travel(active.SpireId);
        return true;
    }

    string SpireName(uint id) => _conn.Db.Spire.SpireId.Find(id) is Spire s ? $"{s.Direction}({id})@w{s.WorldId}" : $"?({id})";

    string TunnelText(uint id) => _conn.Db.Tunnel.SpireId.Find(id) is Tunnel t ? $"{t.Charge:F1} {t.Status} linked {t.ConnectedWorldId?.ToString() ?? "-"}" : "?";

    string NearestTunnelText(Vector3 p)
    {
        var w = BotWorld.Current(_conn, _me);
        if (w is null) return "?";
        var s = _conn.Db.Spire.WorldId.Filter(w.WorldId).OrderBy(x => Vector3.Distance(BotWorld.Anchor(x), p)).FirstOrDefault();
        return s is null ? "?" : $"{SpireName(s.SpireId)} {Vector3.Distance(BotWorld.Anchor(s), p):F1} from its anchor, {TunnelText(s.SpireId)}";
    }
}
