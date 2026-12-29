namespace Pinora.Core;

public enum UpdateChannel { Installed, Stable, Rc, Beta, Alpha, Legacy }

public static class ReleaseChannels
{
    // Stage is the ordinal SemVer sort key, not a measure of release maturity.
    public static UpdateChannel Stage((Version Number, bool IsStable, int Stage, int Iteration) version) =>
        version.IsStable ? UpdateChannel.Stable : version.Stage switch
        {
            0 => UpdateChannel.Alpha,
            1 => UpdateChannel.Beta,
            2 or 3 => UpdateChannel.Legacy,
            4 => UpdateChannel.Rc,
            _ => throw new InvalidOperationException("Unknown release stage.")
        };

    public static IReadOnlyList<UpdateChannel> Choices(UpdateChannel installed) => installed switch
    {
        UpdateChannel.Alpha => [UpdateChannel.Stable, UpdateChannel.Rc, UpdateChannel.Beta, UpdateChannel.Alpha],
        UpdateChannel.Beta => [UpdateChannel.Stable, UpdateChannel.Rc, UpdateChannel.Beta],
        UpdateChannel.Rc => [UpdateChannel.Stable, UpdateChannel.Rc],
        UpdateChannel.Legacy => [UpdateChannel.Stable, UpdateChannel.Legacy],
        _ => [UpdateChannel.Stable]
    };

    public static UpdateChannel Effective(UpdateChannel installed, UpdateChannel preference) =>
        preference == UpdateChannel.Installed ? installed :
        Choices(installed).Contains(preference) ? preference : UpdateChannel.Stable;
}
