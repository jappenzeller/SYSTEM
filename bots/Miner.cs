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
    /// <summary>The configured color: only for choose_starting_crystal.</summary>
    readonly float _startCrystal;
    readonly string _colorName;
    /// <summary>The crystals the server says the bot holds (the first one also drives the storer).</summary>
    readonly List<float> _crystals = new();

    bool _crystalRequested;
    ulong? _target;
    bool _startPending;
    double _startSentAt;
    MiningSession? _session;
    double _sessionSeenAt;
    bool _idleLogged;

    // M1a keeper (QAI by default, spawns with --Keeper).
    bool _testShipDone;
    bool _testChargeOtherDone;
    bool _yellowTried;
    uint? _keepTarget;
    bool _keepCharging;
    bool _keepStopSent;
    double _keepRetryAt;
    string _keepSkipLogged = "";
    // Time split, seconds: mining (mining or walking to a source), storing, charging (keeper), idle.
    readonly double[] _split = new double[4];
    readonly double[] _splitWindow = new double[4];
    double _splitLoggedAt = Now;
    const double SplitLogEvery = 600;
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
        // Starting crystals are primaries only (visuals pass 3): Red, Green or Blue. Anything
        // else is refused with a log line and the name default is used instead.
        if (!BotConfig.StartingColors.Contains(_colorName, StringComparer.OrdinalIgnoreCase))
        {
            var fallback = config.DefaultCrystalColor;
            log($"CrystalColor '{_colorName}' refused: a starting crystal must be Red, Green or Blue; using {fallback}.");
            _colorName = fallback;
        }
        _startCrystal = Frequencies.Parse(_colorName)
            ?? throw new ArgumentException($"CrystalColor '{_colorName}' is not a base color");
        _storer = new Storer(conn, me, config, log, _startCrystal);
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

        conn.Reducers.OnChargeTunnel += (ctx, spireId) =>
        {
            if (ctx.Event.CallerIdentity != _me || !_keepCharging) return;
            if (ctx.Event.Status is Status.Failed(var r))
            {
                _keepCharging = false;
                _keepRetryAt = Now + 30;
                _log($"Keeper: charge_tunnel({SpireName(spireId)}) failed: {r}; retrying in 30 s.");
            }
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
                    _log("TestCrystalChecks: calling choose_starting_crystal(Yellow), expecting \"not a starting color\".");
                    _conn.Reducers.ChooseStartingCrystal(Frequencies.Parse("Yellow")!.Value);
                }
                _log($"No crystal; calling choose_starting_crystal({_colorName}).");
                _conn.Reducers.ChooseStartingCrystal(_startCrystal);
                if (_config.TestCrystalChecks)
                {
                    _log("TestCrystalChecks: calling it again, expecting \"already have a starting crystal\".");
                    _conn.Reducers.ChooseStartingCrystal(_startCrystal);
                }
            }
            return;
        }
        if (_config.TestCrystalChecks && !_yellowTried)
        {
            // Visuals pass 3: the server checks the color before "already have", so a bot that
            // has a crystal can still check the primaries-only rule.
            _yellowTried = true;
            _log("TestCrystalChecks: calling choose_starting_crystal(Yellow), expecting \"not a starting color (Red, Green or Blue)\".");
            _conn.Reducers.ChooseStartingCrystal(Frequencies.Parse("Yellow")!.Value);
        }
        // The crystals come from the server rows, never from the config (M1a part 2 fix).
        if (crystals.Count != _crystals.Count || crystals.Any(c => !_crystals.Any(k => Frequencies.SameMode(k, c.Frequency))))
        {
            _crystals.Clear();
            _crystals.AddRange(crystals.Select(c => c.Frequency));
            _storer.Crystal = _crystals[0];
            _target = null;
            var held = string.Join(", ", _crystals.Select(Frequencies.Name));
            _log(Frequencies.SameMode(_crystals[0], _startCrystal)
                ? $"Crystal (server): {held}."
                : $"Crystal (server): {held}; mining with it, not the config's {_colorName}.");
        }
        _crystalRequested = true;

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

        if (_config.TestShipTo > 0 && !_testShipDone && _conn.Db.StorageDevice.Owner.Find(_me) is StorageDevice td)
        {
            _testShipDone = true;
            var comp = new List<WaveSample> { new(_crystals[0], 1f, 0f, _config.TestShipCount) };
            _log($"TestShipTo: send_from_storage(device {td.DeviceId}, {Frequencies.Describe(comp)}, {SpireName(_config.TestShipTo)}); tunnel {TunnelText(_config.TestShipTo)}.");
            _conn.Reducers.SendFromStorage(td.DeviceId, comp, new DeviceTarget.Tunnel(_config.TestShipTo));
        }

        if (_config.TestChargeOther > 0 && !_testChargeOtherDone)
        {
            _testChargeOtherDone = true;
            _log($"TestChargeOther: calling charge_tunnel({SpireName(_config.TestChargeOther)}) from {BotWorld.Name(BotWorld.Current(_conn, _me))}.");
            _conn.Reducers.ChargeTunnel(_config.TestChargeOther);
        }

        if (_config.IsKeeper && KeeperStep(walker, dt)) { Account(2, dt); return; }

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
            Account(0, dt);
            return; // stay put while mining
        }

        var inv = _conn.Db.Inventory.Owner.Find(_me);
        if (inv is not null && (inv.TotalPackets + inv.ReservedPackets >= InventoryCap || _storer.WantsStoreNow(inv) || _storer.Busy))
        {
            // Store (slice 5b: a stream), then mine again.
            if (_storer.Update(walker, dt, inv)) { Account(1, dt); return; }
            if (!_idleLogged) _log($"Inventory full ({InventoryText()}); idling.");
            _idleLogged = true;
            Account(3, dt);
            return;
        }
        _idleLogged = false;
        Account(0, dt);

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

    /// <summary>Adds dt to a time-split bucket; logs the split every 10 min.</summary>
    void Account(int bucket, float dt)
    {
        _split[bucket] += dt;
        _splitWindow[bucket] += dt;
        if (Now - _splitLoggedAt < SplitLogEvery) return;
        _splitLoggedAt = Now;
        string Pct(double[] a, int i) => $"{100 * a[i] / Math.Max(1e-6, a.Sum()):F0}%";
        _log($"Time split, last 10 min: mining {Pct(_splitWindow, 0)}, storing {Pct(_splitWindow, 1)}, charging {Pct(_splitWindow, 2)}, idle {Pct(_splitWindow, 3)}; since start ({_split.Sum() / 60:F0} min): mining {Pct(_split, 0)}, storing {Pct(_split, 1)}, charging {Pct(_split, 2)}, idle {Pct(_split, 3)}.");
        Array.Clear(_splitWindow);
    }

    /// <summary>
    /// M1a keeper: among the Active links on the bot's world below the tuning's keeper_threshold
    /// (and with a deficit of at least MinDeficit), charge the one with the best charge points
    /// per packet for what the keeper holds (harmonic efficiency with tuning.harmonic_w3), ties
    /// to the lowest charge: from the inventory first (walk under it, charge_tunnel; the server
    /// takes only packets with efficiency above 0), else by shipping from storage (only packets
    /// with efficiency above 0; the bot keeps mining meanwhile). True while the keeper is in
    /// control (walking to a link or waiting for its charge to come back).
    /// </summary>
    bool KeeperStep(SphereWalker walker, float dt)
    {
        if (_keepCharging)
        {
            bool busy = _conn.Db.OutboundStream.Owner.Find(_me) is not null
                || _conn.Db.NetworkTransfer.Owner.Filter(_me).Any(t => t.Kind == TransferKind.Charge && t.DeviceId is null);
            if (busy) return true;
            _keepCharging = false;
            _log($"Keeper: charge of {SpireName(_keepTarget ?? 0)} done; tunnel {TunnelText(_keepTarget ?? 0)}. Inventory {InventoryText()}.");
            _keepTarget = null;
        }
        var world = BotWorld.Current(_conn, _me);
        if (world is null) return false;
        float threshold = _storer.KeeperThreshold, w3 = _storer.W3;
        var low = _conn.Db.Spire.WorldId.Filter(world.WorldId)
            .Select(s => (s, t: _conn.Db.Tunnel.SpireId.Find(s.SpireId)!))
            .Where(x => x.t is not null && x.t.Status == TunnelStatus.Active && x.t.Charge < threshold
                && 100f - x.t.Charge >= _config.MinDeficit && BotWorld.TunnelFrequency(x.s.Direction) is not null)
            .OrderBy(x => x.t.Charge)
            .ToList();
        if (low.Count == 0)
        {
            if (_keepTarget is not null) _log("Keeper: every link is above the threshold again.");
            _keepTarget = null;
            _keepStopSent = false;
            return false;
        }
        // Inventory first: the link the inventory charges best (ties: lowest charge; stay on the
        // current target while it is as good as the best).
        var inv = _conn.Db.Inventory.Owner.Find(_me);
        var invPick = PickLink(low, inv?.Composition, w3);
        bool canWalkCharge = false;
        if (invPick.HasValue && inv is not null)
        {
            var (ps, pt, pe) = invPick.Value;
            var pf = BotWorld.TunnelFrequency(ps.Direction);
            uint useful = (uint)inv.Composition.Where(w => Frequencies.Efficiency(w.Frequency, pf, w3) > 0f).Sum(w => (long)w.Count);
            uint need = (uint)MathF.Ceiling((100f - pt.Charge) * 5f / pe);
            canWalkCharge = inv.ReservedPackets == 0 && useful >= Math.Min(100u, need)
                && Now >= _keepRetryAt && _conn.Db.OutboundStream.Owner.Find(_me) is null;
        }
        if (canWalkCharge)
        {
            var (link, tn, best) = invPick!.Value;
            LogSkip(low, link, tn, best, "inventory");
            if (_keepTarget != link.SpireId)
                _log($"Keeper: {SpireName(link.SpireId)} at {tn!.Charge:F1} is below {threshold:F0}; charging it from the inventory ({InventoryText()}).");
            _keepTarget = link.SpireId;
            if (_conn.Db.MiningSession.Miner.Find(_me) is not null && !_keepStopSent)
            {
                _keepStopSent = true;
                _conn.Reducers.StopMining();
            }
            // M1a final: charge_tunnel has no range check; any tunnel on the bot's world.
            _keepCharging = true;
            _keepStopSent = false;
            _log($"Keeper: calling charge_tunnel({SpireName(link.SpireId)}); tunnel {TunnelText(link.SpireId)}.");
            _conn.Reducers.ChargeTunnel(link.SpireId);
            return true;
        }
        // From storage, while the bot keeps mining (M1a final: only a device on this world).
        if (_conn.Db.StorageDevice.Owner.Find(_me) is StorageDevice d && d.WorldId == world.WorldId && _storer.CanShip(d) && Total(d.Reserved) == 0
            && PickLink(low, d.Composition, w3) is { } dp)
        {
            LogSkip(low, dp.s, dp.t, dp.e, $"device {d.DeviceId}");
            _storer.ShipFromStorage(d, true, dp.s.SpireId);
        }
        return false;
    }

    /// <summary>
    /// The link with the best charge points per packet for <paramref name="held"/> (the best
    /// efficiency among the held colors), ties to the lowest charge; the current keep target
    /// wins ties. Null if nothing held charges any of them.
    /// </summary>
    (Spire s, Tunnel t, float e)? PickLink(List<(Spire s, Tunnel t)> links, List<WaveSample>? held, float w3)
    {
        if (held is null) return null;
        (Spire s, Tunnel t, float e)? pick = null;
        foreach (var (s, t) in links)
        {
            var f = BotWorld.TunnelFrequency(s.Direction);
            float e = held.Where(w => w.Count > 0).Select(w => Frequencies.Efficiency(w.Frequency, f, w3)).DefaultIfEmpty(0f).Max();
            if (e <= 0f) continue;
            if (pick is not { } p || e > p.e + 1e-4f
                || MathF.Abs(e - p.e) <= 1e-4f && (s.SpireId == _keepTarget || p.t.Charge > t.Charge && p.s.SpireId != _keepTarget))
                pick = (s, t, e);
        }
        return pick;
    }

    /// <summary>Logs once per (pick, lowest) pair when the keeper passes over a lower link for a better match.</summary>
    void LogSkip(List<(Spire s, Tunnel t)> low, Spire pick, Tunnel pt, float pe, string from)
    {
        var (ls, lt) = low[0];
        if (ls.SpireId == pick.SpireId) return;
        var key = $"{pick.SpireId}/{ls.SpireId}/{from}";
        if (key == _keepSkipLogged) return;
        _keepSkipLogged = key;
        float le = 0f;
        var held = from == "inventory" ? _conn.Db.Inventory.Owner.Find(_me)?.Composition : _conn.Db.StorageDevice.Owner.Find(_me)?.Composition;
        if (held is not null)
            le = held.Where(w => w.Count > 0).Select(w => Frequencies.Efficiency(w.Frequency, BotWorld.TunnelFrequency(ls.Direction), _storer.W3)).DefaultIfEmpty(0f).Max();
        _log($"Keeper: skipping {SpireName(ls.SpireId)} at {lt.Charge:F1} (best efficiency {le:F2} from {from}) for {SpireName(pick.SpireId)} at {pt.Charge:F1} (efficiency {pe:F2}).");
    }

    static uint Total(List<WaveSample> c) => (uint)c.Sum(w => (long)w.Count);

    bool Matches(Source s) => s.Composition.Any(w => w.Count > 0 && _crystals.Any(c => Frequencies.SameMode(w.Frequency, c)));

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

    string SpireName(uint id) => _conn.Db.Spire.SpireId.Find(id) is Spire s ? $"{BotWorld.Label(s.Direction)}({id})@w{s.WorldId}" : $"?({id})";

    string TunnelText(uint id) => _conn.Db.Tunnel.SpireId.Find(id) is Tunnel t ? $"{t.Charge:F1} {t.Status} linked {t.ConnectedWorldId?.ToString() ?? "-"}" : "?";

    string NearestTunnelText(Vector3 p)
    {
        var w = BotWorld.Current(_conn, _me);
        if (w is null) return "?";
        var s = _conn.Db.Spire.WorldId.Filter(w.WorldId).OrderBy(x => Vector3.Distance(BotWorld.Anchor(x), p)).FirstOrDefault();
        return s is null ? "?" : $"{SpireName(s.SpireId)} {Vector3.Distance(BotWorld.Anchor(s), p):F1} from its anchor, {TunnelText(s.SpireId)}";
    }
}
