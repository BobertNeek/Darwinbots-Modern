using Darwinbots.Desktop.Core;
using Xunit;

namespace Darwinbots.Desktop.Core.Tests;

public sealed class ResidentLabStorageTests
{
    private sealed class Room : IDisposable
    {
        private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("darwinbots-resident-");
        public string FullName => _folder.FullName;
        public void Dispose() => _folder.Delete(recursive: true);
    }

    [Fact]
    public void ResidentCheckpointPublishesNewFileButNeverReplacesOldSave()
    {
        using var room = new Room();
        var path = Path.Combine(room.FullName, "Colony.dbres");
        byte[] bytes = """{"fixture":"managed byte transport only"}"""u8.ToArray();
        ResidentLabClient.SaveNewLocalCheckpoint(path, bytes);
        Assert.Equal(bytes, ResidentLabClient.ReadLocalCheckpoint(path));
        Assert.Throws<IOException>(() => ResidentLabClient.SaveNewLocalCheckpoint(path, [1, 2, 3]));
        Assert.Equal(bytes, File.ReadAllBytes(path));
        Assert.Equal(new[] { path }, Directory.GetFiles(room.FullName));
    }

    [Fact]
    public void ResidentCheckpointRefusesOrdinarySaveNamesAndIncompleteSize()
    {
        using var room = new Room();
        var ordinary = Path.Combine(room.FullName, "Ordinary.db3s");
        File.WriteAllBytes(ordinary, [9, 5]);
        Assert.Throws<IOException>(() => ResidentLabClient.SaveNewLocalCheckpoint(ordinary, [3]));
        Assert.Throws<IOException>(() => ResidentLabClient.ReadLocalCheckpoint(ordinary));
        Assert.Equal(new byte[] { 9, 5 }, File.ReadAllBytes(ordinary));
        var empty = Path.Combine(room.FullName, "Empty.dbres");
        File.WriteAllBytes(empty, []);
        Assert.Throws<IOException>(() => ResidentLabClient.ReadLocalCheckpoint(empty));
        Assert.Throws<IOException>(() => ResidentLabClient.SaveNewLocalCheckpoint(Path.Combine(room.FullName, "New.dbres"), []));
        Assert.Equal(2, Directory.GetFiles(room.FullName).Length);
    }

    [Fact]
    public void StagedCheckpointDoesNotLingerWhenFinalPublishFails()
    {
        using var room = new Room();
        var destination = Path.Combine(room.FullName, "Blocked.dbres");
        Directory.CreateDirectory(destination);
        File.WriteAllText(Path.Combine(destination, "sentinel.txt"), "existing data");
        Assert.ThrowsAny<IOException>(() => ResidentLabClient.SaveNewLocalCheckpoint(destination, [2, 9]));
        Assert.Equal("existing data", File.ReadAllText(Path.Combine(destination, "sentinel.txt")));
        Assert.Empty(Directory.GetFiles(room.FullName));
    }
}
