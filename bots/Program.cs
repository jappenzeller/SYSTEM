using System.Diagnostics;
using Microsoft.Extensions.Configuration;
using SystemBots;

// The process runs sessions (see BotSession) until Ctrl+C or a fatal error. When a session
// drops, a new one is built after a backoff of 1, 2, 4 … 60 s; the backoff resets after a
// session that stayed up for 60 s.

var config = new ConfigurationBuilder()
    .SetBasePath(AppContext.BaseDirectory)
    .AddJsonFile("appsettings.json", optional: true)
    .AddJsonFile("appsettings.local.json", optional: true)
    .AddCommandLine(args)
    .Build()
    .Get<BotConfig>() ?? new BotConfig();

void Log(string message) => Console.WriteLine($"{DateTime.Now:HH:mm:ss} [{config.BotName}] {message}");

const double MaxBackoff = 60, StableUptime = 60;

bool stop = false;
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    stop = true;
};

double backoff = 1;
var downClock = new Stopwatch(); // since the last connected session dropped
bool first = true;
while (!stop)
{
    // Read the token each time: the first connection may have just written it.
    string? token;
    try
    {
        token = File.Exists(config.TokenFile) ? File.ReadAllText(config.TokenFile).Trim() : null;
    }
    catch (Exception e)
    {
        Log($"Can't read the token file {Path.GetFullPath(config.TokenFile)}: {e.Message}. Exiting.");
        return 1;
    }
    if (first)
        Log(token is null
            ? $"No token file at {Path.GetFullPath(config.TokenFile)}; connecting as a new identity."
            : $"Using token from {Path.GetFullPath(config.TokenFile)}.");

    var session = new BotSession(config, Log, () => stop, first ? null : downClock.Elapsed.TotalSeconds);
    var end = session.Run(token);
    first = false;
    if (end == SessionEnd.Fatal)
    {
        Log($"Fatal: {session.Reason}. Exiting.");
        return 1;
    }
    if (end == SessionEnd.Stopped) break;

    if (session.Uptime >= StableUptime) backoff = 1;
    if (session.Uptime > 0 || !downClock.IsRunning) downClock.Restart();
    Log(session.Uptime > 0
        ? $"Disconnected after {session.Uptime:F0} s up: {session.Reason}. Reconnecting in {backoff:F0} s."
        : $"No connection: {session.Reason}. Retrying in {backoff:F0} s.");

    var wait = Stopwatch.StartNew();
    while (!stop && wait.Elapsed.TotalSeconds < backoff) Thread.Sleep(100);
    backoff = Math.Min(backoff * 2, MaxBackoff);
}

Log("Stopped.");
return 0;
