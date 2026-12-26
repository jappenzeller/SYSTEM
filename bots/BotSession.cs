using System.Diagnostics;
using SpacetimeDB;
using SpacetimeDB.Types;
using DbEnvironment = SpacetimeDB.Types.Environment;

namespace SystemBots;

/// <summary>How a session ended.</summary>
public enum SessionEnd
{
    /// <summary>Ctrl+C.</summary>
    Stopped,
    /// <summary>Lost or never got the connection; the caller reconnects after a backoff.</summary>
    Disconnected,
    /// <summary>Can't go on (a failed first join): the process exits.</summary>
    Fatal,
}

/// <summary>
/// One connection and everything that uses it: the walker, miner, storer and all callbacks.
/// Nothing outlives a session; a new session rebuilds its state from the tables, like a
/// fresh start (a stream still running on the server is left alone: the storer waits for it).
/// </summary>
public sealed class BotSession
{
    readonly BotConfig _config;
    readonly Action<string> _log;
    readonly Func<bool> _stopRequested;
    readonly double? _downSeconds;

    DbConnection? _conn;
    Identity? _me;
    bool _subscriptionReady;
    bool _ended;
    SessionEnd _end = SessionEnd.Disconnected;
    string _reason = "";
    readonly Stopwatch _clock = Stopwatch.StartNew();
    double? _connectedAt;

    bool _joinSent;
    bool _doubleJoinSent;
    SphereWalker? _walker;
    Miner? _miner;
    string? _gateText;

    /// <summary>Seconds the session stayed connected (0 if it never connected).</summary>
    public double Uptime => _connectedAt is double t ? _clock.Elapsed.TotalSeconds - t : 0;
    public string Reason => _reason;

    /// <param name="downSeconds">Seconds since the previous session dropped (null on the first one).</param>
    public BotSession(BotConfig config, Action<string> log, Func<bool> stopRequested, double? downSeconds)
    {
        _config = config;
        _log = log;
        _stopRequested = stopRequested;
        _downSeconds = downSeconds;
    }

    /// <summary>Connects and runs until disconnect, a fatal error or Ctrl+C.</summary>
    public SessionEnd Run(string? token)
    {
        var conn = _conn = DbConnection.Builder()
            .WithUri(_config.ServerUrl)
            .WithDatabaseName(_config.Database)
            .WithToken(token)
            .OnConnect(OnConnect)
            .OnConnectError(e => End(SessionEnd.Disconnected, $"connection failed: {e.Message}"))
            .OnDisconnect((_, e) => End(SessionEnd.Disconnected, e is null ? "closed by the server" : e.Message))
            .Build();

        conn.Reducers.OnJoin += (ctx, name) =>
        {
            if (ctx.Event.CallerIdentity != _me) return;
            if (ctx.Event.Status is Status.Committed) _log($"join(\"{name}\") committed.");
            else if (ctx.Event.Status is Status.Failed(var reason))
            {
                _log($"join(\"{name}\") failed: {reason}");
                // A failed first join leaves the bot without a row. The test double join must fail.
                if (!_doubleJoinSent) End(SessionEnd.Fatal, $"join failed: {reason}");
            }
        };
        conn.Reducers.OnUpdatePosition += (ctx, _, _) =>
        {
            if (ctx.Event.CallerIdentity == _me && ctx.Event.Status is Status.Failed(var reason))
                _log($"update_position failed: {reason}");
        };

        double lastTick = 0, lastSend = 0, lastPlayerLog = 0;
        double sendInterval = 1.0 / Math.Max(_config.PositionHz, 0.1f);
        while (!_ended)
        {
            if (_stopRequested()) { End(SessionEnd.Stopped, "Ctrl+C"); break; }
            conn.FrameTick();
            double now = _clock.Elapsed.TotalSeconds;
            float dt = (float)(now - lastTick);
            lastTick = now;

            if (_subscriptionReady && _me is Identity me && GateAllows())
            {
                if (_walker is null) StartLoop(conn, me, now, ref lastPlayerLog);
                else
                {
                    _miner!.Update(_walker, dt);
                    if (now - lastSend >= sendInterval && !_miner.HoldPosition)
                    {
                        lastSend = now;
                        var p = _walker.Position;
                        var r = _walker.Rotation;
                        conn.Reducers.UpdatePosition(new Vec3(p.X, p.Y, p.Z), new Quat(r.X, r.Y, r.Z, r.W));
                    }
                    if (now - lastPlayerLog >= 10)
                    {
                        lastPlayerLog = now;
                        LogOnline(conn);
                        LogSources(conn, _walker.Position);
                    }
                }
            }
            Thread.Sleep(10);
        }

        if (conn.IsActive)
        {
            conn.Disconnect();
            var deadline = _clock.Elapsed.TotalSeconds + 2;
            while (_clock.Elapsed.TotalSeconds < deadline && conn.IsActive)
            {
                conn.FrameTick();
                Thread.Sleep(10);
            }
        }
        return _end;
    }

    void End(SessionEnd end, string reason)
    {
        if (_ended) return;
        _ended = true;
        _end = end;
        _reason = reason;
    }

    void OnConnect(DbConnection c, Identity identity, string token)
    {
        _me = identity;
        _connectedAt = _clock.Elapsed.TotalSeconds;
        File.WriteAllText(_config.TokenFile, token);
        _log(_downSeconds is double d
            ? $"Reconnected as identity {identity} after {d:F1} s down."
            : $"Connected as identity {identity}.");

        c.SubscriptionBuilder()
            .OnApplied(_ => _subscriptionReady = true)
            .OnError((_, e) => End(SessionEnd.Disconnected, $"subscription error: {e.Message}"))
            .AddQuery(q => q.From.ServerConfig())
            .AddQuery(q => q.From.Tuning())
            .AddQuery(q => q.From.WorldState())
            .AddQuery(q => q.From.DeviceStream())
            .AddQuery(q => q.From.Player())
            .AddQuery(q => q.From.World())
            .AddQuery(q => q.From.Spire())
            .AddQuery(q => q.From.Tunnel())
            .AddQuery(q => q.From.Circuit())
            .AddQuery(q => q.From.Source())
            .AddQuery(q => q.From.Crystal())
            .AddQuery(q => q.From.Inventory())
            .AddQuery(q => q.From.MiningSession())
            .AddQuery(q => q.From.PacketFlight())
            .AddQuery(q => q.From.StorageDevice())
            .AddQuery(q => q.From.Transfer())
            .AddQuery(q => q.From.NetworkTransfer())
            .AddQuery(q => q.From.OutboundStream())
            .Subscribe();
    }

    /// <summary>
    /// The bot's own copy of the environment rules (the server enforces them anyway): a test
    /// spawn doesn't run in Production, and test-only flags only run in Local or Test. Checked
    /// every frame, so the loop pauses and resumes when the environment changes. Logs each change.
    /// </summary>
    bool GateAllows()
    {
        var env = _conn!.Db.ServerConfig.Id.Find(0)?.Environment ?? DbEnvironment.Production;
        bool testEnv = env is DbEnvironment.Local or DbEnvironment.Test;
        string? refusal = null;
        if (!testEnv && _config.IsTestSpawn)
            refusal = $"Environment is {env} and this bot is a test spawn (BotKind={_config.BotKind}): not running the loop.";
        else if (!testEnv && _config.TestFlags.Count > 0)
            refusal = $"Environment is {env}: test-only flags ({string.Join(", ", _config.TestFlags)}) are refused outside Local or Test. Not running the loop.";
        string text = refusal ?? $"Environment is {env}: running.";
        if (text != _gateText)
        {
            _gateText = text;
            _log(text);
        }
        return refusal is null;
    }

    void StartLoop(DbConnection conn, Identity me, double now, ref double lastPlayerLog)
    {
        // Positions are sent only once the bot's own row exists.
        if (conn.Db.Player.Identity.Find(me) is Player row)
        {
            _log($"Player row found. Name: {row.Name ?? "(none)"}. Position: ({row.Position.X:F2}, {row.Position.Y:F2}, {row.Position.Z:F2}).");
            _walker = new SphereWalker(new(row.Position.X, row.Position.Y, row.Position.Z), new Random());
            lastPlayerLog = now;
            LogWorld(conn, row);
            _miner = new Miner(conn, me, _config, _log);
            if (_config.TestDoubleJoin && !_doubleJoinSent)
            {
                _doubleJoinSent = true;
                _log($"TestDoubleJoin: calling join(\"{_config.BotName}\") again; expecting \"already joined\".");
                conn.Reducers.Join(_config.BotName);
            }
        }
        else if (!_joinSent)
        {
            _joinSent = true;
            _log($"No player row; calling join(\"{_config.BotName}\").");
            conn.Reducers.Join(_config.BotName);
        }
    }

    void LogOnline(DbConnection conn)
    {
        var online = conn.Db.Player.Iter()
            .Where(pl => pl.Online)
            .Select(pl => pl.Name ?? pl.Identity.ToString()[..8])
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();
        _log($"Online ({online.Count}): {string.Join(", ", online)}");
    }

    // Every 10 s: circuits, sources by state, total packets, nearest resting source.
    void LogSources(DbConnection conn, System.Numerics.Vector3 me)
    {
        var sources = conn.Db.Source.Iter().ToList();
        var byState = string.Join(", ", Enum.GetValues<SourceState>()
            .Select(st => $"{st} {sources.Count(s => s.State == st)}"));
        long packets = sources.Sum(s => (long)s.TotalPackets);
        var nearest = sources
            .Where(s => s.State == SourceState.Resting)
            .Select(s => (s, d: System.Numerics.Vector3.Distance(me,
                new System.Numerics.Vector3(s.ToPosition.X, s.ToPosition.Y, s.ToPosition.Z))))
            .OrderBy(t => t.d)
            .FirstOrDefault();
        string near = nearest.s is null
            ? "(none)"
            : $"#{nearest.s.SourceId} at {nearest.d:F1} units: {Frequencies.Describe(nearest.s.Composition)}";
        _log($"Circuits {conn.Db.Circuit.Count}; sources {sources.Count} ({byState}); packets {packets}; nearest resting {near}.");
    }

    // Once, when the loop starts: world/spire/tunnel counts and the genesis spire nearest to the bot.
    void LogWorld(DbConnection conn, Player me)
    {
        int worlds = conn.Db.World.Count, spires = conn.Db.Spire.Count, tunnels = conn.Db.Tunnel.Count;
        var genesis = conn.Db.World.Iter().FirstOrDefault(w => w.X == 0 && w.Y == 0 && w.Z == 0);
        string nearest = "(none)";
        if (genesis is not null)
        {
            var p = me.Position;
            var best = conn.Db.Spire.WorldId.Filter(genesis.WorldId)
                .Select(s => (s, d: MathF.Sqrt(
                    (s.SpherePosition.X - p.X) * (s.SpherePosition.X - p.X) +
                    (s.SpherePosition.Y - p.Y) * (s.SpherePosition.Y - p.Y) +
                    (s.SpherePosition.Z - p.Z) * (s.SpherePosition.Z - p.Z))))
                .OrderBy(t => t.d)
                .FirstOrDefault();
            if (best.s is not null) nearest = $"{BotWorld.Label(best.s.Direction)} (spire {best.s.SpireId}, {best.d:F1} units)";
        }
        _log($"World: {worlds} world(s), {spires} spires, {tunnels} tunnels. Nearest spire: {nearest}.");
    }
}
