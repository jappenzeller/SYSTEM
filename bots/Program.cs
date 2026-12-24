using System.Diagnostics;
using Microsoft.Extensions.Configuration;
using SpacetimeDB;
using SpacetimeDB.Types;
using SystemBots;

var config = new ConfigurationBuilder()
    .SetBasePath(AppContext.BaseDirectory)
    .AddJsonFile("appsettings.json", optional: true)
    .AddJsonFile("appsettings.local.json", optional: true)
    .AddCommandLine(args)
    .Build()
    .Get<BotConfig>() ?? new BotConfig();

string Tag() => $"[{config.BotName}]";
void Log(string message) => Console.WriteLine($"{DateTime.Now:HH:mm:ss} {Tag()} {message}");

string? savedToken = File.Exists(config.TokenFile) ? File.ReadAllText(config.TokenFile).Trim() : null;
Log(savedToken is null
    ? $"No token file at {Path.GetFullPath(config.TokenFile)}; connecting as a new identity."
    : $"Using token from {Path.GetFullPath(config.TokenFile)}.");

Identity? myIdentity = null;
bool subscriptionReady = false;
bool running = true;
int exitCode = 0;

var conn = DbConnection.Builder()
    .WithUri(config.ServerUrl)
    .WithDatabaseName(config.Database)
    .WithToken(savedToken)
    .OnConnect((c, identity, token) =>
    {
        myIdentity = identity;
        File.WriteAllText(config.TokenFile, token);
        Log($"Connected as identity {identity}.");

        c.SubscriptionBuilder()
            .OnApplied(_ => subscriptionReady = true)
            .OnError((_, e) => { Log($"Subscription error: {e.Message}"); running = false; exitCode = 1; })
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
    })
    .OnConnectError(e => { Log($"Connection failed: {e.Message}"); running = false; exitCode = 1; })
    .OnDisconnect((_, e) =>
    {
        Log(e is null ? "Disconnected." : $"Disconnected with error: {e.Message}");
        running = false;
    })
    .Build();

bool joinSent = false;
bool doubleJoinSent = false;

conn.Reducers.OnJoin += (ctx, name) =>
{
    if (ctx.Event.CallerIdentity != myIdentity) return;
    if (ctx.Event.Status is Status.Committed)
    {
        Log($"join(\"{name}\") committed.");
    }
    else if (ctx.Event.Status is Status.Failed(var reason))
    {
        Log($"join(\"{name}\") failed: {reason}");
        // A failed first join leaves the bot without a row: nothing to do but stop.
        // The test double join is expected to fail, so keep running.
        if (!doubleJoinSent) { running = false; exitCode = 1; }
    }
};
conn.Reducers.OnUpdatePosition += (ctx, _, _) =>
{
    if (ctx.Event.CallerIdentity == myIdentity && ctx.Event.Status is Status.Failed(var reason))
        Log($"update_position failed: {reason}");
};

Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    running = false;
};

var clock = Stopwatch.StartNew();
double lastTick = 0, lastSend = 0, lastPlayerLog = 0;
double sendInterval = 1.0 / Math.Max(config.PositionHz, 0.1f);
SphereWalker? walker = null;
Miner? miner = null;

while (running)
{
    conn.FrameTick();

    double now = clock.Elapsed.TotalSeconds;
    float dt = (float)(now - lastTick);
    lastTick = now;

    if (subscriptionReady && myIdentity is Identity me)
    {
        if (walker is null)
        {
            // Positions are sent only once the bot's own row exists.
            if (conn.Db.Player.Identity.Find(me) is Player row)
            {
                Log($"Player row found. Name: {row.Name ?? "(none)"}. Position: ({row.Position.X:F2}, {row.Position.Y:F2}, {row.Position.Z:F2}).");
                walker = new SphereWalker(new(row.Position.X, row.Position.Y, row.Position.Z), new Random());
                lastPlayerLog = now;
                LogWorld(row);
                miner = new Miner(conn, me, config, Log);
                if (config.TestDoubleJoin && !doubleJoinSent)
                {
                    doubleJoinSent = true;
                    Log($"TestDoubleJoin: calling join(\"{config.BotName}\") again; expecting \"already joined\".");
                    conn.Reducers.Join(config.BotName);
                }
            }
            else if (!joinSent)
            {
                joinSent = true;
                Log($"No player row; calling join(\"{config.BotName}\").");
                conn.Reducers.Join(config.BotName);
            }
        }
        else
        {
            miner!.Update(walker, dt);

            if (now - lastSend >= sendInterval && !miner.HoldPosition)
            {
                lastSend = now;
                var p = walker.Position;
                var r = walker.Rotation;
                conn.Reducers.UpdatePosition(new Vec3(p.X, p.Y, p.Z), new Quat(r.X, r.Y, r.Z, r.W));
            }

            if (now - lastPlayerLog >= 10)
            {
                lastPlayerLog = now;
                var online = conn.Db.Player.Iter()
                    .Where(pl => pl.Online)
                    .Select(pl => pl.Name ?? pl.Identity.ToString()[..8])
                    .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                Log($"Online ({online.Count}): {string.Join(", ", online)}");
                LogSources(walker.Position);
            }
        }
    }

    Thread.Sleep(10);
}

// Once, after the subscription is applied and the bot's row exists:
// world/spire/tunnel counts and the genesis spire nearest to the bot.
// Every 10 s: circuits, sources by state, total packets, nearest resting source.
void LogSources(System.Numerics.Vector3 me)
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
    Log($"Circuits {conn.Db.Circuit.Count}; sources {sources.Count} ({byState}); packets {packets}; nearest resting {near}.");
}

void LogWorld(Player me)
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
        if (best.s is not null) nearest = $"{best.s.Direction} (spire {best.s.SpireId}, {best.d:F1} units)";
    }
    Log($"World: {worlds} world(s), {spires} spires, {tunnels} tunnels. Nearest spire: {nearest}.");
}

if (conn.IsActive)
{
    conn.Disconnect();
    var deadline = clock.Elapsed.TotalSeconds + 2;
    while (clock.Elapsed.TotalSeconds < deadline && conn.IsActive)
    {
        conn.FrameTick();
        Thread.Sleep(10);
    }
}

return exitCode;
