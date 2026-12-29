using System;
using System.Collections.Generic;
using System.Diagnostics.Tracing;
using System.Globalization;
using System.IO;
using System.Threading;
using Pinora.App.Workflows;

namespace Pinora.App;

// One bounded session survives closing Settings. Only listen while the user opts in.
internal sealed class CaptureDiagnostics : EventListener
{
    internal static CaptureDiagnostics Session { get; } = new();
    internal const int Capacity = 500;
    private readonly Queue<string> entries = new(Capacity);
    private bool recording;

    internal bool Recording
    {
        get { lock (entries) return recording; }
        set
        {
            // The preferences UI serializes changes. EventSource callbacks may arrive on any thread.
            lock (entries)
            {
                if (recording == value) return;
                recording = value;
            }
            if (value) EnableEvents(CaptureMetrics.Log, EventLevel.Informational);
            else DisableEvents(CaptureMetrics.Log);
        }
    }

    protected override void OnEventWritten(EventWrittenEventArgs e)
    {
        if (e.EventSource != CaptureMetrics.Log) return;
        // Never stringify arbitrary payloads, EventSource errors or exception messages.
        string? detail = (e.EventId, e.Payload) switch
        {
            (2, [double ms, int displays]) => FormattableString.Invariant($"DesktopFrozen ms={ms:F2} displays={displays}"),
            (3, [double ms]) => Timing("OverlayReady", ms),
            (4, [double ms]) => Timing("SelectionReady", ms),
            (5, [double ms]) => Timing("CopyCompleted", ms),
            (6, [double ms]) => Timing("SaveCompleted", ms),
            (7, [double ms]) => Timing("PinCreated", ms),
            (8, [int code]) => $"OperationFailed HRESULT=0x{code:X8}",
            _ => null
        };
        if (detail == null) return;
        Append(detail);

        static string Timing(string stage, double ms) => FormattableString.Invariant($"{stage} ms={ms:F2}");
    }

    internal void Record(RemoteStage stage, RemoteDiagnostic diagnostic, TimeSpan duration)
    {
        if (Recording) Append(diagnostic.Summary(stage, duration));
    }

    private void Append(string detail)
    {
        lock (entries)
        {
            if (!recording) return;
            if (entries.Count == Capacity) entries.Dequeue();
            entries.Enqueue(DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture) + " " + detail);
        }
    }

    internal void Clear()
    {
        lock (entries) entries.Clear();
    }

    internal string[] Snapshot()
    {
        lock (entries) return entries.ToArray();
    }

    internal static void Export(SaveTarget destination, string version, string[] snapshot, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var header = $"Pinora {version} | Windows {Environment.OSVersion.Version} | UTC";
        var temporary = Path.Combine(Path.GetDirectoryName(destination.FileName)!, $".pinora-{Guid.NewGuid():N}.tmp");
        bool created = false;
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                using var writer = new StreamWriter(stream);
                writer.WriteLine(header);
                foreach (var line in snapshot) writer.WriteLine(line);
            }
            token.ThrowIfCancellationRequested();
            destination.Commit(temporary);
            created = false;
        }
        finally
        {
            if (created)
            {
                try { File.Delete(temporary); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
    }
}
