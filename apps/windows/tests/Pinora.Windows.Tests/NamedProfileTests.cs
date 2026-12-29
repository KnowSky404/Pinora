using System.IO;
using Pinora.App.Workflows;
using Pinora.Core;
using Xunit;
using MemorySlots = Pinora.Windows.Tests.RemoteSettingsDraftTests.MemorySlots;

namespace Pinora.Windows.Tests;

public sealed class NamedProfileTests
{
    private static readonly ProfileSlot[] Ocr = ProfileSlot.For(ServiceKind.RemoteOcr).ToArray();
    private static readonly ProfileSlot Translation = ProfileSlot.For(ServiceKind.RemoteTranslation).ElementAt(1);
    private static readonly ServiceProfile Model = new(ServiceKind.RemoteOcr, "https://example.invalid/v1", "daily");
    private static readonly ProfileEntry Backup = new("工作", Model with { Model = "backup" });

    [Fact]
    public void NamedSlotsKeepLegacyBytesAndSelectionsStayInTheWindow()
    {
        Assert.Equal(7, ProfileSlot.All.Select(s => s.Key).Distinct().Count());
        Assert.Empty(ProfileSlot.For(ServiceKind.LocalTranslation));
        Assert.True(Assert.Single(ProfileSlot.For(ServiceKind.MicroBin)).IsDefault);
        var slots = new MemorySlots();
        string legacy = " " + Model.Encode(Model.Kind);
        slots.Values[RemoteSlot.Ocr] = legacy;
        var draft = new RemoteSettingsDraft(slots);
        Assert.Equal(Model, draft.Profile(Model.Kind));
        draft.Select(Ocr[1]);
        Assert.False(draft.Changed);
        Assert.Null(draft.Profile(Model.Kind));
        draft.Stage(Ocr[1], Backup);
        Assert.Equal(Backup.Profile, draft.Profile(Model.Kind));
        Assert.True(draft.Changed);
        Assert.Null(new RemoteSettingsDraft(slots).Entry(Ocr[1]));
        draft.Commit(new(), false, () => { });
        Assert.Equal(legacy, slots.Values[RemoteSlot.Ocr]);
        string json = slots.Values[RemoteSlot.OcrOne];
        Assert.Equal(2, slots.Values.Count);
        Assert.DoesNotContain(Backup.Name, Backup.ToString());
        Assert.DoesNotContain(Model.Address, Backup.Profile.ToString());

        // An older client can still change the original profile without losing the named one.
        slots.Values[RemoteSlot.Ocr] = (Model with { Model = "new" }).Encode(Model.Kind);
        var reopened = new RemoteSettingsDraft(slots);
        Assert.Same(Ocr[0], reopened.Selected(Model.Kind));
        Assert.Equal("new", reopened.Profile(Model.Kind)?.Model);
        Assert.Equal(Backup, reopened.Entry(Ocr[1]));
        reopened.Stage(Ocr[1], null);
        reopened.Stage(Ocr[1], Backup);
        Assert.False(reopened.Changed);
        Assert.Equal(json, slots.Values[RemoteSlot.OcrOne]);
        reopened.Stage(Ocr[1], null);
        reopened.Commit(new(), false, () => { });
        Assert.Equal(RemoteSlot.Ocr, Assert.Single(slots.Values).Key);
    }

    [Theory]
    [InlineData("")]
    [InlineData("默认")]
    [InlineData("默认配置")]
    [InlineData("dEFaulT")]
    [InlineData(" peer")]
    [InlineData("peer ")]
    [InlineData("a\tb")]
    [InlineData("a\u202eb")]
    [InlineData("a\u2029b")]
    [InlineData("a\ufffdb")]
    [InlineData("012345678901234567890123456789012")]
    public void InvalidNamesAreRejectedBeforeWriting(string name) =>
        Assert.Throws<ArgumentException>(() => Ocr[1].Encode(Backup with { Name = name }));

    [Fact]
    public void NameLimitCountsUnicodeCharactersAndRejectsMalformedInput()
    {
        string name = string.Concat(Enumerable.Repeat("🌕", 32));
        Assert.True(ProfileSlot.ValidName(name));
        Assert.False(ProfileSlot.ValidName(name + "x"));
        Assert.False(ProfileSlot.ValidName("x\ud800"));
    }

    [Fact]
    public void OnlyNamesWithinTheSamePurposeMustBeUnique()
    {
        var draft = new RemoteSettingsDraft(new MemorySlots());
        var entry = Backup with { Name = "Daily" };
        draft.Stage(Ocr[1], entry);
        Assert.Throws<ArgumentException>(() => draft.Stage(Ocr[2], Backup with { Name = "daily" }));
        Assert.Throws<ArgumentException>(() => draft.Stage(Translation, entry));
        Assert.Throws<ArgumentException>(() => draft.Stage(Ocr[0], entry));
        draft.Stage(Translation, entry with { Profile = Model with { Kind = Translation.Kind, Target = 1 } });
        draft.Stage(Ocr[1], entry with { Name = "DAILY" });
        draft.Stage(Ocr[2], Backup);
        Assert.Equal("Daily", draft.Entry(Translation)?.Name);
        Assert.Equal("DAILY", draft.Entry(Ocr[1])?.Name);
    }

    [Theory]
    [InlineData("\"Version\":2")]
    [InlineData("\"Version\":1,\"Name\":\"other\"")]
    [InlineData("\"Version\":1,\"Password\":\"not-a-credential\"")]
    [InlineData("\"Version\":1,\"Version\":1")]
    public void UnknownDuplicateOrFutureFieldsCannotBecomeActive(string header)
    {
        var json = Ocr[1].Encode(Backup)!.Replace("\"Version\":1", header);
        var slots = new MemorySlots();
        slots.Values[Ocr[1].Key] = json;
        var draft = new RemoteSettingsDraft(slots);
        Assert.True(draft.CanReset(Ocr[1]));
        Assert.Null(draft.Entry(Ocr[1]));
        Assert.False(draft.Unavailable(Ocr[2]));
        Assert.False(draft.Changed);
        Assert.Throws<RemoteSaveException>(() => draft.Stage(Ocr[1], Backup));
        Assert.Throws<RouteUnavailableException>(() => draft.VerifyProbe(Ocr[1]));
        Assert.Equal(json, Assert.Single(slots.Values).Value);
    }

    [Fact]
    public void MalformedNestedProfilesAndOversizedPayloadsAreIsolated()
    {
        string valid = Ocr[1].Encode(Backup)!;
        var slots = new MemorySlots();
        foreach (string invalid in new[] {
            valid.Replace("\"Kind\":2", "\"Kind\":1"),
            valid.Replace("\"AutoCopy\":false", "\"AutoCopy\":true"),
            valid.Replace("\"Model\":", "\"Key\":\"extra\",\"Model\":"),
            valid.Replace("\"Model\":", "\"Model\":\"dup\",\"Model\":"),
            valid.PadLeft(2561)
        })
        {
            slots.Values[Ocr[1].Key] = invalid;
            Assert.True(new RemoteSettingsDraft(slots).CanReset(Ocr[1]));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnreadablePeerPreventsUncheckedNamesWithoutBlockingOtherEdits(bool existing)
    {
        var slots = new MemorySlots();
        slots.Values[Ocr[1].Key] = Ocr[1].Encode(Backup with { Name = "Daily" })!;
        if (existing) slots.Values[Ocr[2].Key] = Ocr[2].Encode(Backup)!;
        slots.FailRead = key => key == Ocr[1].Key;
        var draft = new RemoteSettingsDraft(slots);
        slots.FailRead = _ => false;
        Assert.Throws<ArgumentException>(() => draft.Stage(Ocr[2], Backup with { Name = "daily" }));
        Assert.False(draft.Changed);
        if (existing) draft.Stage(Ocr[2], Backup with { Profile = Model });
        draft.Stage(Translation, new("Daily", Model with { Kind = Translation.Kind }));
        draft.Commit(new(), false, () => { });
        var recovered = new RemoteSettingsDraft(slots);
        Assert.Equal("Daily", recovered.Entry(Ocr[1])?.Name);
        Assert.Equal("Daily", recovered.Entry(Translation)?.Name);
        Assert.Equal(existing ? Model : null, recovered.Entry(Ocr[2])?.Profile);
    }

    [Fact]
    public void UnreadableSlotsCannotBeErasedAndBlockRecovery()
    {
        var slots = new MemorySlots { FailRead = key => key == RemoteSlot.OcrOne };
        slots.Values[RemoteSlot.Pending] = "review";
        slots.Values[RemoteSlot.OcrOne] = Ocr[1].Encode(Backup)!;
        var draft = new RemoteSettingsDraft(slots);
        Assert.True(draft.Unavailable(Ocr[1]));
        Assert.False(draft.CanReset(Ocr[1]));
        Assert.Throws<RemoteSaveException>(() => draft.Stage(Ocr[1], null));
        Assert.Throws<RemoteSaveException>(() => draft.Commit(new(), true, () => Assert.Fail()));
        Assert.Equal(2, slots.Values.Count);
        Assert.Throws<InvalidOperationException>(() => RemoteProxyStore.Read(slots));
    }

    [Fact]
    public void ExplicitResetRequiresReviewOnInterruptionAndRollsBackExactBytes()
    {
        var slots = new MemorySlots();
        slots.Values[RemoteSlot.Pending] = "review";
        slots.Values[RemoteSlot.OcrOne] = "{";
        slots.Values[RemoteSlot.OcrTwo] = " " + Ocr[2].Encode(Backup);
        var original = slots.Values.ToArray();
        var draft = new RemoteSettingsDraft(slots);
        draft.Stage(Ocr[1], null);
        draft.Stage(Ocr[2], Backup with { Name = "revised" });
        Assert.True(draft.Changed);
        Assert.Throws<RemoteSaveException>(() => draft.Commit(new(), false, () => Assert.Fail()));
        Assert.Throws<IOException>(() => draft.Commit(new(), true, () => throw new IOException()));
        Assert.Equal(original, slots.Values);
        draft.Commit(new(), true, () => { });
        var reopened = new RemoteSettingsDraft(slots);
        Assert.False(reopened.NeedsReview);
        Assert.False(reopened.Unavailable(Ocr[1]));
        Assert.Null(reopened.Entry(Ocr[1]));
        Assert.Equal("revised", reopened.Entry(Ocr[2])?.Name);
        Assert.Equal(new RemoteProxy(), RemoteProxyStore.Read(slots));
    }

    [Fact]
    public void ProbeRechecksTheConfirmedSlotAndCommitRechecksAllOriginals()
    {
        var slots = new MemorySlots();
        var draft = new RemoteSettingsDraft(slots);
        draft.Stage(Ocr[1], Backup);
        draft.Select(Ocr[1]);
        var selected = draft.Selected(Model.Kind);
        draft.Select(Ocr[2]);
        slots.Values[RemoteSlot.OcrOne] = Ocr[1].Encode(Backup with { Name = "external" })!;
        Assert.True(Assert.Throws<RouteUnavailableException>(() => draft.VerifyProbe(selected)).Changed);
        draft.VerifyProbe(Ocr[2]);
        Assert.Throws<RemoteSaveException>(() => draft.Commit(new(), false, () => Assert.Fail()));
        Assert.Equal("external", new RemoteSettingsDraft(slots).Entry(Ocr[1])?.Name);
        Assert.Single(slots.Values);
    }
}
