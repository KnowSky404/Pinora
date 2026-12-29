using System.IO;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Xunit;

namespace Pinora.Windows.Tests;

public sealed class SaveTargetTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory();

    public void Dispose() => folder.Delete(true);

    [Theory]
    [InlineData("png", "89504E470D0A1A0A")]
    [InlineData("jpg", "FFD8FF")]
    [InlineData("webp", "52494646")]
    [InlineData("txt", "")]
    public async Task LateFileSurvivesUntilItsOwnReplacementIsApproved(string extension, string signature)
    {
        string first = Path.Combine(folder.FullName, $"first.{extension}");
        string next = Path.Combine(folder.FullName, $"next.{extension}");
        File.WriteAllText(first, "declined");
        var picks = new Queue<string>([first, next]);
        var prompts = new List<string>();
        var fresh = await SaveTarget.Choose(picks.Dequeue, path => { prompts.Add(path); return false; }, default);
        Assert.Equal(first, Assert.Single(prompts));
        Assert.Equal(new SaveTarget(next), fresh);

        File.WriteAllText(next, "late arrival");
        string[] snapshot = ["sample event"];
        void Write(SaveTarget target)
        {
            if (extension == "txt") CaptureDiagnostics.Export(target, "test", snapshot);
            else CaptureOutput.Save(new Whiteboard(16, 12, false).Create(), target);
        }

        await StaThread.Run(() => Assert.Throws<IOException>(() => Write(fresh!)));
        Assert.Equal("late arrival", File.ReadAllText(next));
        Assert.Equal("sample event", Assert.Single(snapshot));
        Assert.Equal([first, next], Directory.GetFiles(folder.FullName).Order());

        prompts.Clear();
        picks.Enqueue(next);
        var approved = await SaveTarget.Choose(picks.Dequeue, path => { prompts.Add(path); return true; }, default);
        Assert.Equal(next, Assert.Single(prompts));
        Assert.Equal(new SaveTarget(next, Overwrite: true), approved);
        await StaThread.Run(() => Write(approved!));
        if (extension == "txt") Assert.Contains("sample event", File.ReadAllLines(next));
        else Assert.True(File.ReadAllBytes(next).AsSpan().StartsWith(Convert.FromHexString(signature)));
        Assert.Equal("declined", File.ReadAllText(first));
        Assert.Equal([first, next], Directory.GetFiles(folder.FullName).Order());
    }

    [Fact]
    public void CancelledExportKeepsTheApprovedFileAndSession()
    {
        string path = Path.Combine(folder.FullName, "log.txt");
        File.WriteAllText(path, "keep");
        string[] events = ["event"];
        Assert.Throws<OperationCanceledException>(() =>
            CaptureDiagnostics.Export(new(path, Overwrite: true), "test", events, new(true)));
        Assert.Equal("keep", File.ReadAllText(path));
        Assert.Equal("event", Assert.Single(events));
        Assert.Equal(path, Assert.Single(Directory.GetFiles(folder.FullName)));
    }

    [Fact]
    public async Task CancellingAfterDecliningAnExistingFileReturnsNoTarget()
    {
        string path = Path.Combine(folder.FullName, "existing.png");
        File.WriteAllText(path, "original");
        var picks = new Queue<string?>([path, null]);
        int prompts = 0;
        Assert.Null(await SaveTarget.Choose(picks.Dequeue, _ => { prompts++; return false; }, default));
        Assert.Equal(1, prompts);
        Assert.Equal("original", File.ReadAllText(path));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationDuringSelectionOrConfirmationPreventsAuthorization(bool duringConfirmation)
    {
        string path = Path.Combine(folder.FullName, "existing.png");
        File.WriteAllText(path, "original");
        using var stop = new CancellationTokenSource();
        int prompts = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => SaveTarget.Choose(
            () => { if (!duringConfirmation) stop.Cancel(); return path; },
            _ => { prompts++; stop.Cancel(); return true; }, stop.Token));
        Assert.Equal(duringConfirmation ? 1 : 0, prompts);
        Assert.Equal("original", File.ReadAllText(path));
    }
}
