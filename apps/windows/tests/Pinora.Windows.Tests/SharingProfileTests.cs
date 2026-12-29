using System.IO;
using Pinora.App.Workflows;
using Xunit;

namespace Pinora.Windows.Tests;

public sealed class SharingProfileTests
{
    private const ServiceKind Sharing = ServiceKind.MicroBin;
    private static readonly ServiceProfile Profile = new(Sharing, "https://example.invalid/", User: "sample", AutoCopy: true);

    [Fact]
    public void CreateLoadAndDeleteUseOnlyTheSingleSharingSlotAndRecoveryCheck()
    {
        var slots = new LoadSlots();
        Assert.Empty(ProfileChoice.Read(Sharing, slots));
        ProfileChoice.ReadDefault(Sharing, slots).WriteDefault(Profile.Encode(Sharing), slots);
        var choice = Assert.Single(ProfileChoice.Read(Sharing, slots));
        Assert.True(choice.Slot.IsDefault);
        Assert.Equal(Profile, choice.Verify(slots));
        ProfileChoice.ReadDefault(Sharing, slots).WriteDefault(null, slots);
        Assert.Null(slots.Data[RemoteSlot.Upload]);
        Assert.Equal([RemoteSlot.Upload, RemoteSlot.Upload], slots.Writes);
        Assert.All(slots.Reads, slot => Assert.True(slot is RemoteSlot.Pending or RemoteSlot.Upload));
    }

    [Fact]
    public void InterruptedSettingsBlockBothInitialLoadAndUseOfAnEarlierChoice()
    {
        var slots = new LoadSlots();
        slots.Data[RemoteSlot.Upload] = Profile.Encode(Sharing);
        var choice = Assert.Single(ProfileChoice.Read(Sharing, slots));
        slots.Reads.Clear();
        slots.Data[RemoteSlot.Pending] = "review";
        Assert.Throws<InvalidDataException>(() => ProfileChoice.Read(Sharing, slots));
        Assert.Throws<InvalidDataException>(() => choice.Verify(slots));
        Assert.Equal([RemoteSlot.Pending, RemoteSlot.Pending], slots.Reads);
        Assert.Empty(slots.Writes);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReadableDamageAllowsExplicitRepairOrRemovalWithoutClearingRecovery(bool remove)
    {
        var slots = new LoadSlots();
        slots.Data[RemoteSlot.Upload] = "{";
        Assert.False(Assert.Single(ProfileChoice.Read(Sharing, slots)).Available);
        slots.Data[RemoteSlot.Pending] = "review";
        string? next = remove ? null : Profile.Encode(Sharing);
        ProfileChoice.ReadDefault(Sharing, slots).WriteDefault(next, slots);
        Assert.Equal(next, slots.Data[RemoteSlot.Upload]);
        Assert.Equal("review", slots.Data[RemoteSlot.Pending]);
        Assert.Equal(RemoteSlot.Upload, Assert.Single(slots.Writes));
    }

    [Fact]
    public void ConsentDoesNotSurviveCreationChangeRemovalOrPermissionLoss()
    {
        var slots = new LoadSlots();
        var absent = ProfileChoice.ReadDefault(Sharing, slots);
        var saved = Profile.Encode(Sharing);
        slots.Data[RemoteSlot.Upload] = saved;
        Assert.Throws<InvalidDataException>(() => absent.WriteDefault(saved, slots));

        var current = ProfileChoice.ReadDefault(Sharing, slots);
        var choice = Assert.Single(ProfileChoice.Read(Sharing, slots));
        slots.Data[RemoteSlot.Upload] = saved + " "; // Same profile, different raw snapshot.
        Assert.Throws<InvalidDataException>(() => choice.Verify(slots));
        Assert.Throws<InvalidDataException>(() => current.WriteDefault(null, slots));
        slots.Data.Remove(RemoteSlot.Upload);
        Assert.Throws<InvalidDataException>(() => current.WriteDefault(saved, slots));

        slots.Data[RemoteSlot.Upload] = saved;
        slots.Denied = RemoteSlot.Upload;
        Assert.False(Assert.Single(ProfileChoice.Read(Sharing, slots)).Available);
        Assert.Throws<UnauthorizedAccessException>(() => ProfileChoice.ReadDefault(Sharing, slots));
        Assert.Throws<UnauthorizedAccessException>(() => choice.Verify(slots));
        Assert.Throws<UnauthorizedAccessException>(() => current.WriteDefault(null, slots));
        Assert.Empty(slots.Writes);
    }

    [Fact]
    public void StaleSettingsCannotDeleteTheProfileSavedInTheSharingWindow()
    {
        var slots = new LoadSlots();
        slots.Data[RemoteSlot.Upload] = Profile.Encode(Sharing);
        var draft = new RemoteSettingsDraft(slots);
        draft.Stage(draft.Selected(Sharing), null);
        var updated = (Profile with { AutoCopy = false }).Encode(Sharing);
        ProfileChoice.ReadDefault(Sharing, slots).WriteDefault(updated, slots);

        Assert.Throws<RemoteSaveException>(() => draft.Commit(draft.Proxy, false, () => Assert.Fail()));
        Assert.Equal(RemoteSlot.Upload, Assert.Single(slots.Writes));
        Assert.Equal(updated, slots.Data[RemoteSlot.Upload]);
    }
}
