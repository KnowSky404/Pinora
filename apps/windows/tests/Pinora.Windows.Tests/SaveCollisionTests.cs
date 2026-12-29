using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinora.App.Workflows;
using Xunit;

namespace Pinora.Windows.Tests;

public sealed class SaveCollisionTests
{
    [Fact]
    public Task FileCreatedDuringEncodingSurvivesSaveAs() => StaThread.Run(() =>
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            string path = Path.Combine(directory.FullName, "new.webp");
            var source = new ConcurrentWriter(path);
            Assert.False(File.Exists(path));
            var error = Record.Exception(() => CaptureOutput.Save(source, path));
            Assert.Equal("other writer", File.ReadAllText(path));
            Assert.IsType<IOException>(error);
            Assert.Equal(path, Assert.Single(Directory.GetFiles(directory.FullName)));
        }
        finally { directory.Delete(true); }
    });

    // Interleave a second writer after the encoder opens its temporary file.
    private sealed class ConcurrentWriter(string path) : BitmapSource
    {
        public override int PixelWidth => 4;
        public override int PixelHeight => 4;
        public override PixelFormat Format => PixelFormats.Bgra32;
        protected override Freezable CreateInstanceCore() => new ConcurrentWriter(path);

        public override void CopyPixels(Array pixels, int stride, int offset)
        {
            Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!, ".pinora-*.tmp"));
            using var writer = new StreamWriter(File.Open(path, FileMode.CreateNew));
            writer.Write("other writer");
        }
    }
}
