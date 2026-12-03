using System.Globalization;
using System.Text.Json.Nodes;
using Resurgence.Server;

namespace Resurgence.Server.Tests;

public class BackupCommandTests : IDisposable
{
    readonly string tmp = Directory.CreateTempSubdirectory("dbbackup").FullName;
    readonly string data, bak;
    readonly Store store;

    public BackupCommandTests()
    {
        (data, bak) = (Path.Combine(tmp, "data"), Path.Combine(tmp, "bak"));
        Directory.CreateDirectory(data);
        store = new Store(Path.Combine(data, "state.db"));
        store.CreateAccount(1, "one", new JsonObject { ["user_id"] = 1, ["handle"] = "one" });
        _ = store.JwtKey;  // state.db.jwtkey beside the database
    }

    public void Dispose() => Fixtures.DeleteDir(tmp);

    static string Today => DateTime.UtcNow.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

    [Fact]
    public void TheCopyHoldsTheAccountAndNothingElseIsCopied()
    {
        DbBackup.Run(data, bak, 7);
        var copy = Path.Combine(bak, $"state-{Today}.db");
        Assert.Equal([copy], Directory.GetFiles(bak));  // no jwtkey, no WAL files
        Assert.True(new Store(copy).AccountExists(1));
    }

    [Fact]
    public void OnlyTheNewestCopiesStayAndARepeatTheSameDayIsFine()
    {
        Directory.CreateDirectory(bak);
        foreach (var day in new[] { "20200101", "20200102", "20200103" })
            File.WriteAllText(Path.Combine(bak, $"state-{day}.db"), "old");
        DbBackup.Run(data, bak, 2);
        Assert.Equal([$"state-20200103.db", $"state-{Today}.db"], Directory.GetFiles(bak).Select(Path.GetFileName).Order());
        DbBackup.Run(data, bak, 2);
        Assert.Equal(2, Directory.GetFiles(bak).Length);
    }

    [Fact]
    public void AKilledRunsHalfWrittenCopyIsRemovedAndTheDaysCopyIsReplacedWhole()
    {
        Directory.CreateDirectory(bak);
        File.WriteAllText(Path.Combine(bak, $"state-{Today}.db"), "old");
        File.WriteAllText(Path.Combine(bak, $"state-{Today}.db.part"), "half");
        File.WriteAllText(Path.Combine(bak, $"state-{Today}.db.part-journal"), "journal");
        File.WriteAllText(Path.Combine(bak, "state-20200101.db.part"), "half of another day");
        DbBackup.Run(data, bak, 7);
        Assert.Equal([$"state-{Today}.db"], Directory.GetFiles(bak).Select(Path.GetFileName));  // no .part of any day stays
        Assert.True(new Store(Path.Combine(bak, $"state-{Today}.db")).AccountExists(1));
    }

    [Fact]
    public void AnOperatorsSafetyCopyBesideTheStateIsNotCopied()
    {
        File.Copy(Path.Combine(data, "state.db"), Path.Combine(data, "state-before-x.db"));
        Directory.CreateDirectory(bak);
        foreach (var day in new[] { "20200101", "20200102" })
            File.WriteAllText(Path.Combine(bak, $"state-{day}.db"), "old");
        DbBackup.Run(data, bak, 2);
        Assert.Equal([$"state-20200102.db", $"state-{Today}.db"], Directory.GetFiles(bak).Select(Path.GetFileName).Order());
    }

    [Fact]
    public void AnOperatorsCopyWithAnEightCharacterTagIsNeitherCountedNorDeleted()
    {
        Directory.CreateDirectory(bak);
        foreach (var f in new[] { "state-20200101.db", "state-20200102.db", "state-abcdefgh.db", "state-1.db", "state-.db" })
            File.WriteAllText(Path.Combine(bak, f), "old");
        DbBackup.Run(data, bak, 2);
        Assert.Equal(["state-.db", "state-1.db", "state-20200102.db", $"state-{Today}.db", "state-abcdefgh.db"], Directory.GetFiles(bak).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void ASecondRunWhileOneIsRunningFailsAndLeavesTheFolderAlone()
    {
        Directory.CreateDirectory(bak);
        using (new FileStream(Path.Combine(bak, "backup.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.ThrowsAny<IOException>(() => DbBackup.Run(data, bak, 7));
            Assert.Equal(["backup.lock"], Directory.GetFiles(bak).Select(Path.GetFileName));
        }
        DbBackup.Run(data, bak, 7);  // the lock is free again
        Assert.Equal([$"state-{Today}.db"], Directory.GetFiles(bak).Select(Path.GetFileName));
    }

    [Fact]
    public void AFailedRunRemovesItsOwnPart()
    {
        Directory.CreateDirectory(Path.Combine(bak, $"state-{Today}.db"));  // the rename onto the day's copy fails
        Assert.ThrowsAny<Exception>(() => DbBackup.Run(data, bak, 7));
        Assert.Empty(Directory.GetFiles(bak));
    }
}
