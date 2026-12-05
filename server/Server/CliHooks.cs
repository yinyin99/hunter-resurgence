namespace Resurgence.Server;

/// <summary>What Program.cs lets a test replace so it can run the entry point in the test process: how a command exits and what ends `serve`.</summary>
static class CliHooks
{
    /// <summary>Ends the process with this exit code; a test throws instead, so the command stops there as it would.</summary>
    internal static Action<int> Exit = Environment.Exit;

    /// <summary>Cancelled: `serve` shuts the server down and returns (default: never, the process ends it).</summary>
    internal static CancellationToken Stop;
}
