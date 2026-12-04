using System.Text;
using System.Text.Json.Nodes;
using Darwinbots.Desktop.Services;
using Xunit;

namespace Darwinbots.Desktop.Tests;

public sealed class LastStartProvenanceTests
{
    [Theory]
    [InlineData("reopened.db3s")]
    [InlineData(null)]
    public async Task OnlyMatchingOwnersAdmittedSourceMayBeRelabeled(string? backing)
    {
        var dir = Directory.CreateTempSubdirectory("db-current-last-start-");
        try
        {
            var storage = new AvaloniaDesktopStorageService(dir.FullName);
            var original = """{ "StartupId":"A", "LoadSavePath":"old.db3s", "FutureProperty":[3,4] }""";
            await storage.SaveLastStartAsync(Encoding.UTF8.GetBytes(original));
            var path = Assert.IsType<string>(storage.FindLastStart());
            Assert.True(await storage.RepairLastStartRecoverySourceAsync("B", "old.db3s", backing));
            Assert.True(await storage.RepairLastStartRecoverySourceAsync("A", "other.db3s", backing));
            Assert.True(await storage.RepairLastStartRecoverySourceAsync("A", "old.db3s", "old.db3s"));
            Assert.Equal(original, await File.ReadAllTextAsync(path));
            Assert.True(await storage.RepairLastStartRecoverySourceAsync("A", "old.db3s", backing));
            var edited = JsonNode.Parse(await File.ReadAllTextAsync(path))!.AsObject();
            Assert.True(edited.ContainsKey("LoadSavePath"));
            Assert.Equal(backing, (string?)edited["LoadSavePath"]);
            Assert.Equal("A", (string?)edited["StartupId"]);
            Assert.Equal("[3,4]", edited["FutureProperty"]!.ToJsonString());
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public async Task MalformedRecipeIsNotModifiedOrReplaced()
    {
        var dir = Directory.CreateTempSubdirectory("db-unreadable-last-start-");
        try
        {
            var storage = new AvaloniaDesktopStorageService(dir.FullName);
            await storage.SaveLastStartAsync("not json"u8.ToArray());
            Assert.False(await storage.RepairLastStartRecoverySourceAsync("A", "old.db3s", null));
            Assert.Equal("not json", await File.ReadAllTextAsync(storage.FindLastStart()!));
        }
        finally { dir.Delete(true); }
    }
}
