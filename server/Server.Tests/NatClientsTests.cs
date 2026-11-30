using Resurgence.Server;

namespace Resurgence.Server.Tests;

/// <summary>The punch-through server's list of clients: the lookup, and that a file which changes, vanishes or is damaged never throws.</summary>
public class NatClientsTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("natclients").FullName;
    string File_ => Path.Combine(dir, "clients");

    public void Dispose() => Directory.Delete(dir, true);

    [Fact]
    public void TestTheListIsReadAgainWhenTheFileChanges()
    {
        var clients = new NatClients(File_);
        Assert.Null(clients.Ipv4Of("1"));  // no file yet
        File.WriteAllText(File_, "1 192.0.2.1 32303 5\n2 192.0.2.2 32304 6\n");
        Assert.Equal(("192.0.2.1", "192.0.2.2", null), (clients.Ipv4Of("1"), clients.Ipv4Of("2"), clients.Ipv4Of("3")));
        File.WriteAllText(File_, "2 192.0.2.9 32304 7\n");  // 1 disconnected, 2 came back from elsewhere
        Assert.Equal((null, "192.0.2.9"), (clients.Ipv4Of("1"), clients.Ipv4Of("2")));
        File.WriteAllText(File_, "");
        Assert.Null(clients.Ipv4Of("2"));
        File.Delete(File_);
        Assert.Null(clients.Ipv4Of("2"));
    }

    [Fact]
    public void TestAnUnreadableFileKnowsNobody()
    {
        Directory.CreateDirectory(File_);  // a folder where the file should be
        Assert.Null(new NatClients(File_).Ipv4Of("1"));
        Assert.Null(new NatClients(Path.Combine(dir, "no", "such", "folder")).Ipv4Of("1"));
    }

    [Fact]
    public void TestOnlyWholeWellFormedLinesCount()
    {
        File.WriteAllText(File_, "1 192.0.2.1 1 1\nx 192.0.2.2 1 1\n3 192.0.2 1 1\n4 192.0.2.4 70000 1\n5 192.0.2.5 1\n 6 192.0.2.6 1 1\n7 2001:db8::7 1 1\n8 192.0.2.8 1 1");
        var clients = new NatClients(File_);
        Assert.Equal("192.0.2.1", clients.Ipv4Of("1"));
        foreach (var id in new[] { "x", "3", "4", "5", "6", "7", "8" })
            Assert.Null(clients.Ipv4Of(id));  // 8 is the last line, cut before its newline
    }

    [Fact]
    public void TestAClientIsLackedOnlyByAWholeCurrentList()
    {
        var clock = DateTime.UtcNow;
        var clients = new NatClients(File_, () => clock);
        Assert.False(clients.Lacks("1"));  // no file: proves nothing
        File.WriteAllText(File_, "");
        Assert.False(clients.Lacks("1"));  // current and empty: a punch-through server that just started or nobody reaches proves nothing
        File.WriteAllText(File_, "2 192.0.2.2 1 1\n");
        Assert.Equal((true, false), (clients.Lacks("1"), clients.Lacks("2")));
        File.WriteAllText(File_, "2 192.0.2.2 1 1\nx y\n");  // a line that is not well formed
        Assert.False(clients.Lacks("1"));
        File.WriteAllText(File_, "2 192.0.2.2 1 1\n1 192.0.2.1 1");  // cut before its end
        Assert.False(clients.Lacks("1"));
        File.WriteAllText(File_, "2 192.0.2.2 1 1\n");
        clock += NatClients.Stale + TimeSpan.FromMinutes(1);
        Assert.False(clients.Lacks("1"));  // stale
    }

    [Fact]
    public void TestAFileNotWrittenForOverThreeMinutesKnowsNobodyAndAnAddressIsNormalised()
    {
        File.WriteAllText(File_, "1 192.000.002.001 1 1\n");
        var written = File.GetLastWriteTimeUtc(File_);
        var clock = written;
        var clients = new NatClients(File_, () => clock);
        Assert.Null(clients.Ipv4Of("2"));
        Assert.Equal("192.0.2.1", clients.Ipv4Of("1"));  // the address as .NET writes it
        clock = written + NatClients.Stale;
        Assert.Equal("192.0.2.1", clients.Ipv4Of("1"));
        clock = written + NatClients.Stale + TimeSpan.FromSeconds(1);
        Assert.Null(clients.Ipv4Of("1"));
        File.WriteAllText(File_, "1 192.0.2.1 1 1\n");  // written again
        File.SetLastWriteTimeUtc(File_, clock);
        Assert.Equal("192.0.2.1", clients.Ipv4Of("1"));
    }

    [Fact]
    public void TestTheListIsCurrentOnlyWhenTheFileIsThereAndFresh()
    {
        var clock = DateTime.UtcNow;
        var clients = new NatClients(File_, () => clock);
        Assert.False(clients.IsCurrent());  // missing
        File.WriteAllText(File_, "");
        File.SetLastWriteTimeUtc(File_, clock);
        Assert.True(clients.IsCurrent());  // empty is a server that just started
        clock += NatClients.Stale + TimeSpan.FromSeconds(1);
        Assert.False(clients.IsCurrent());  // stopped
    }

    [Fact]
    public void TestWithoutASettingThereIsNoList()
    {
        Assert.Null(NatClients.Open(null).Clients);
        Assert.StartsWith("punch-through addresses: off", NatClients.Open(null).Message);
        Assert.Equal("punch-through addresses: from clients", NatClients.Open(File_).Message);
    }
}
