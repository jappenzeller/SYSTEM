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

    public Miner(DbConnection conn, Identity me, BotConfig config, Action<string> log)
    {
        _conn = conn;
        _me = me;
        _config = config;
        _log = log;
        _colorName = config.ResolvedCrystalColor;
        _crystal = Frequencies.Parse(_colorName)
            ?? throw new ArgumentException($"CrystalColor '{_colorName}' is not a base color");
        _storer = new Storer(conn, me, config, log);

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
        if (inv is not null && inv.TotalPackets + inv.ReservedPackets >= InventoryCap)
        {
            // Slice 4: store the whole inventory, then mine again.
            if (_storer.Update(walker, dt, inv)) return;
            if (!_idleLogged) _log($"Inventory full ({InventoryText()}); idling.");
            _idleLogged = true;
            return;
        }
        _idleLogged = false;

        if (_startPending && Now - _startSentAt < 5) return;
        _startPending = false;

        var target = _target is ulong id ? _conn.Db.Source.SourceId.Find(id) : null;
        if (target is null || target.State != SourceState.Resting || !Matches(target))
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

    Source? PickSource(Vector3 me)
    {
        double now = Now;
        return _conn.Db.Source.Iter()
            .Where(s => s.State == SourceState.Resting && Matches(s)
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
}
