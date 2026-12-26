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
    /// <summary>
    /// Starting crystal color: Red, Green or Blue only (other colors are refused with a log line). Empty: by bot name,
    /// Bot1 Green, Bot2 Red, Bot3 Blue, any other Green. Only used for choose_starting_crystal
    /// when the bot has no crystal yet; afterwards the bot mines with the crystal its server
    /// rows hold.
    /// </summary>
    public string CrystalColor { get; set; } = "";
    /// <summary>Test only: a few seconds into each session, walk away until the server ends it for range.</summary>
    public bool TestWalkAway { get; set; } = false;
    /// <summary>
    /// Test only: if the bot has no crystal, call choose_starting_crystal three times in order:
    /// with 0.5 (not a base color; must fail), with its color (must commit), and again (must fail).
    /// </summary>
    public bool TestCrystalChecks { get; set; } = false;
    /// <summary>Test only: before each send, walk to the nearest other cardinal spire's area, so the route crosses several spheres.</summary>
    public bool TestFarStorage { get; set; } = false;
    /// <summary>Test only: right after the bot's storage device appears, call place_storage again (must fail).</summary>
    public bool TestPlaceTwice { get; set; } = false;
    /// <summary>
    /// Test only: place storage on the home world first (if none), try two travels that must fail
    /// (from too far, through a non-Active tunnel), walk to the nearest Active tunnel, travel, then
    /// mine on the new world and send to the home device across worlds.
    /// </summary>
    public bool TestTravel { get; set; } = false;
    /// <summary>Test only: place the storage device under this cardinal spire (e.g. PlusB or +B) instead of where the bot stands.</summary>
    public string StorageNear { get; set; } = "";
    /// <summary>Test only: run the store step once at start with whatever the inventory holds (not only when full).</summary>
    public bool StoreNow { get; set; } = false;
    /// <summary>Test only: the first store step charges the nearest non-full tunnel of the bot's color, even if the device has room.</summary>
    public bool TestChargeFirst { get; set; } = false;
    /// <summary>Test only: this many seconds after the bot's first stream starts, call cancel_stream (0 = never).</summary>
    public float TestCancelAfter { get; set; } = 0f;

    /// <summary>Test only (M1a): once at start, ship TestShipCount packets of the bot's color from its device to this spire's tunnel.</summary>
    public uint TestShipTo { get; set; } = 0;
    public uint TestShipCount { get; set; } = 20;

    /// <summary>Test only (M1a final): once at start, call charge_tunnel on this spire (e.g. one on another world; must fail).</summary>
    public uint TestChargeOther { get; set; } = 0;

    /// <summary>
    /// Account kind as the bot believes it (bot_account is private, so the bot can't read it):
    /// TestSpawn (default) or Qai. A TestSpawn doesn't run its loop in Production. The server
    /// enforces the real kind anyway.
    /// </summary>
    public string BotKind { get; set; } = "TestSpawn";

    /// <summary>
    /// M1a keeper loop: keep the Active links on the bot's world above the tuning's
    /// keeper_threshold (charge from the inventory first, then ship from storage). Default: on
    /// for QAI, off for test spawns.
    /// </summary>
    public bool? Keeper { get; set; }

    public bool IsKeeper => Keeper ?? !IsTestSpawn;

    /// <summary>
    /// M1a part 2: spawns and keepers don't ship to (or charge) a link whose deficit
    /// (100 − charge) is below this many points.
    /// </summary>
    public float MinDeficit { get; set; } = 10f;

    public bool IsTestSpawn => !string.Equals(BotKind, "Qai", StringComparison.OrdinalIgnoreCase);

    /// <summary>The test-only flags that are set; refused outside the Local and Test environments.</summary>
    public List<string> TestFlags
    {
        get
        {
            var set = new List<string>();
            if (TestDoubleJoin) set.Add("TestDoubleJoin");
            if (TestWalkAway) set.Add("TestWalkAway");
            if (TestCrystalChecks) set.Add("TestCrystalChecks");
            if (TestFarStorage) set.Add("TestFarStorage");
            if (TestPlaceTwice) set.Add("TestPlaceTwice");
            if (TestTravel) set.Add("TestTravel");
            if (TestChargeFirst) set.Add("TestChargeFirst");
            if (TestCancelAfter > 0) set.Add("TestCancelAfter");
            if (StorageNear.Length > 0) set.Add("StorageNear");
            if (StoreNow) set.Add("StoreNow");
            if (TestShipTo > 0) set.Add("TestShipTo");
            if (TestChargeOther > 0) set.Add("TestChargeOther");
            return set;
        }
    }

    public string ResolvedCrystalColor => CrystalColor.Length > 0 ? CrystalColor : DefaultCrystalColor;

    /// <summary>The starting color by bot name: Bot2 Red, Bot3 Blue, any other Green.</summary>
    public string DefaultCrystalColor => BotName switch
    {
        "Bot2" => "Red",
        "Bot3" => "Blue",
        _ => "Green",
    };

    /// <summary>The colors a starting crystal may have (primaries only).</summary>
    public static readonly string[] StartingColors = { "Red", "Green", "Blue" };
}
