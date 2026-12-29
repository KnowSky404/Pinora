using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Pinora.App;

internal sealed record SaveTarget(string FileName, bool Overwrite = false)
{
    public string FileName { get; } = Path.GetFullPath(FileName);

    internal static async Task<SaveTarget?> Choose(Func<string?> pick, Func<string, bool> confirm, CancellationToken token)
    {
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var path = pick();
            token.ThrowIfCancellationRequested();
            if (path == null) return null;

            var target = new SaveTarget(path);
            bool exists = await Task.Run(() => File.Exists(target.FileName), token);
            token.ThrowIfCancellationRequested();
            if (!exists) return target;
            if (!confirm(target.FileName)) continue;
            token.ThrowIfCancellationRequested();
            return target with { Overwrite = true };
        }
    }

    internal void Commit(string temporary) => File.Move(temporary, FileName, Overwrite);
}
