namespace SystemBots;

/// <summary>Settings from appsettings.json, appsettings.local.json, then the command line (--Key=Value).</summary>
public sealed class BotConfig
{
    public string ServerUrl { get; set; } = "http://127.0.0.1:3000";
    public string Database { get; set; } = "system";
    public string BotName { get; set; } = "Bot1";
    public string TokenFile { get; set; } = "bot1.token";
    /// <summary>Walking speed along the sphere surface, in units per second.</summary>
    public float WalkSpeed { get; set; } = 10f;
    /// <summary>How many times per second to send update_position.</summary>
    public float PositionHz { get; set; } = 10f;
    /// <summary>Test only: once the bot's row exists, call join again and log the expected "already joined" error.</summary>
    public bool TestDoubleJoin { get; set; } = false;
}
