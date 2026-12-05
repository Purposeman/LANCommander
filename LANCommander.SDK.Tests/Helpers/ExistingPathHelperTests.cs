using System;
using System.IO;
using LANCommander.SDK.Helpers;

namespace LANCommander.SDK.Tests.Helpers;

/// <summary>
/// Mods extracted over a game follow the case of the game's folders, so they end up where the game reads them.
/// </summary>
public class ExistingPathHelperTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ExistingPathHelperTests-" + Guid.NewGuid());

    public ExistingPathHelperTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "system"));
        File.WriteAllText(Path.Combine(_root, "system", "Engine.u"), "");
    }

    public void Dispose() => Directory.Delete(_root, true);

    [Fact]
    public void ExistingFolderInOtherCase_IsUsed()
    {
        Assert.Equal("system/Core.u", ExistingPathHelper.Resolve(_root, "System/Core.u", false));
    }

    [Fact]
    public void ExistingFileInOtherCase_IsReplaced()
    {
        Assert.Equal("system/Engine.u", ExistingPathHelper.Resolve(_root, "SYSTEM/engine.U", false));
    }

    [Fact]
    public void DirectoryEntry_KeepsItsTrailingSlash()
    {
        Assert.Equal("system/", ExistingPathHelper.Resolve(_root, "System/", false));
    }

    [Fact]
    public void NewFolders_AreKeptAsWritten()
    {
        Assert.Equal("system/Textures/New.utx", ExistingPathHelper.Resolve(_root, "System/Textures/New.utx", false));
    }

    [Fact]
    public void MissingRoot_LeavesThePathAlone()
    {
        Assert.Equal("System/Core.u", ExistingPathHelper.Resolve(Path.Combine(_root, "missing"), "System/Core.u", false));
    }

    [Fact]
    public void CaseInsensitiveFileSystem_LeavesThePathAlone()
    {
        Assert.Equal("System/Core.u", ExistingPathHelper.Resolve(_root, "System/Core.u", true));
    }
}
