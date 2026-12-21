using System.IO;
using DebloatManager.Services;
using Xunit;

namespace DebloatManager.Tests;

public class LeftoverCleanerTests
{
    private static readonly string[] Roots = { @"C:\Program Files", @"C:\Users\me\AppData\Local" };
    private static readonly string[] NoOthers = Array.Empty<string>();

    [Theory]
    [InlineData(@"C:\Program Files\VideoLAN\VLC")]
    [InlineData(@"C:\Program Files\VLC\")]
    [InlineData(@"C:\Users\me\AppData\Local\Programs\Foo")]
    public void ProgramFoldersAreEligible(string path)
    {
        Assert.True(LeftoverCleaner.IsSafeToDelete(path, Roots, NoOthers));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("relative\\path")]
    [InlineData(@"C:\")]
    [InlineData(@"C:\Windows")]
    [InlineData(@"C:\Windows\System32")]
    [InlineData(@"C:\xampp")]
    [InlineData(@"D:\Games\Foo")]
    [InlineData(@"C:\Users\me\Documents")]
    [InlineData(@"C:\Program Files")]
    [InlineData(@"C:\Program Files\Common Files")]
    [InlineData(@"C:\Program Files\Common Files\Vendor")]
    [InlineData(@"C:\Program Files\WindowsApps\Foo")]
    [InlineData(@"C:\Program Files\Windows Defender")]
    [InlineData(@"C:\Users\me\AppData\Local\Microsoft\OneDrive")]
    [InlineData(@"C:\Users\me\AppData\Local\Programs")]
    [InlineData(@"C:\Users\me\AppData\Local\Packages\Foo")]
    public void SharedOrUnknownLocationsAreRefused(string? path)
    {
        Assert.False(LeftoverCleaner.IsSafeToDelete(path, Roots, NoOthers));
    }

    [Theory]
    [InlineData(@"C:\Program Files\Vendor", @"C:\Program Files\Vendor\OtherProduct")]
    [InlineData(@"C:\Program Files\Vendor\Product", @"C:\Program Files\Vendor")]
    [InlineData(@"C:\Program Files\Vendor", @"C:\Program Files\Vendor\")]
    public void FoldersUsedByOtherProgramsAreRefused(string path, string other)
    {
        Assert.False(LeftoverCleaner.IsSafeToDelete(path, Roots, new[] { other }));
    }

    [Fact]
    public void SimilarlyNamedFolderDoesNotBlockDeletion()
    {
        Assert.True(LeftoverCleaner.IsSafeToDelete(@"C:\Program Files\Foo", Roots, new[] { @"C:\Program Files\FooBar" }));
    }

    [Fact]
    public async Task FolderIsDeletedCompletely()
    {
        var folder = Directory.CreateTempSubdirectory("debloat-tests-").FullName;
        var nested = Directory.CreateDirectory(Path.Combine(folder, "nested")).FullName;
        await File.WriteAllTextAsync(Path.Combine(nested, "file.txt"), "data");

        var result = await LeftoverCleaner.DeleteFolderAsync(folder);

        Assert.True(result.Success);
        Assert.False(Directory.Exists(folder));
    }

    [Fact]
    public async Task LockedFilesAreReportedInsteadOfThrown()
    {
        var folder = Directory.CreateTempSubdirectory("debloat-tests-").FullName;
        try
        {
            var lockedPath = Path.Combine(folder, "locked.bin");
            await File.WriteAllTextAsync(lockedPath, "data");

            FolderDeleteResult result;
            using (new FileStream(lockedPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                result = await LeftoverCleaner.DeleteFolderAsync(folder);
            }

            Assert.False(result.Success);
            Assert.True(result.RemainingItems > 0);
            Assert.False(string.IsNullOrWhiteSpace(result.FirstError));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
