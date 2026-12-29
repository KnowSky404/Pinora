using System.IO;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Pinora.Core;
using Pinora.Platform.Windows;
using Xunit;

namespace Pinora.Windows.Tests;

public class QuickSaveTests
{
    [Fact]
    public Task NeverReplacesExistingFileAndRejectsUnsafeNamesBeforeWriting() => StaThread.Run(() =>
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var image = new Whiteboard(8, 8, false).Create();
            var settings = new CapturePreferences(OutputNameTemplate: "Doc_$seq$");
            void Save(CapturePreferences preference, CancellationToken token = default) =>
                CaptureOutput.QuickSave(image, root.FullName, preference, DateTime.Today, token);
            Assert.Throws<InvalidDataException>(() => Save(settings with { OutputNameTemplate = "../outside" }));
            Assert.Throws<OperationCanceledException>(() => Save(settings, new(true)));
            Assert.Empty(root.GetFileSystemInfos());
            var output = root.CreateSubdirectory(ShellIdentity.Product);
            string first = Path.Combine(output.FullName, "Doc_001.png");
            File.WriteAllText(first, "preserve");
            Assert.Equal(Path.Combine(output.FullName, "Doc_002.png"),
                CaptureOutput.QuickSave(image, root.FullName, settings, DateTime.Today, default));
            Save(settings);
            Assert.Equal("preserve", File.ReadAllText(first));
            Assert.True(File.Exists(Path.Combine(output.FullName, "Doc_002.png")));
            Assert.True(File.Exists(Path.Combine(output.FullName, "Doc_003.png")));
            var jpg = settings with { Format = "jpeg", OutputNameTemplate = "plain" };
            Save(jpg);
            Save(jpg);
            Assert.True(File.Exists(Path.Combine(output.FullName, "plain-1.jpg")));
            Assert.Equal(5, output.GetFiles().Length);
            Assert.Empty(output.GetFiles("*.tmp"));
        }
        finally
        {
            root.Delete(true);
        }
    });
}
