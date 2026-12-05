namespace Resurgence.Server.Tests;

[Collection("ProcessState")]  // PinScoring sets Scoring's process-wide config
public class ConsoleRouterTests
{
    [Fact]
    public void TestPinningTheScoringAgainKeepsOneRouterLayerAndTheCaptureWorks()
    {
        Fixtures.PinScoring();
        Fixtures.PinScoring();
        Assert.Equal(1, ConsoleRouter.Installed);
        Assert.Equal(["a line"], Fixtures.ConsoleLines(() => Console.WriteLine("a line")));
    }
}
