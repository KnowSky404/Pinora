using System.IO;
using Pinora.App.Workflows;
using Pinora.Core;
using Xunit;

namespace Pinora.Windows.Tests;

public sealed class RemoteSettingsDraftTests
{
    internal sealed class MemorySlots : IRemoteSlots
    {
        internal Dictionary<RemoteSlot, string> Values { get; } = new();
        internal Func<RemoteSlot, bool> FailRead = _ => false;
        internal Func<RemoteSlot, string?, bool> FailWrite = (_, _) => false;
        public string? Read(RemoteSlot slot) => FailRead(slot) ? throw new IOException() : Values.GetValueOrDefault(slot);
        public void Write(RemoteSlot slot, string? value)
        {
            if (FailWrite(slot, value)) throw new IOException();
            if (value == null) Values.Remove(slot);
            else Values[slot] = value;
        }
    }

    private static readonly RemoteProxy Manual = new(ProxyMode.Http, "127.0.0.1", 7890, Upload: ProxyOverride.Direct);
    private static readonly ServiceProfile Translation = new(ServiceKind.RemoteTranslation,
        "https://example.invalid/v1", "example", Target: 1);

    [Fact]
    public void OpeningReadsOnlyTheNineMetadataSlotsOnceUnderTheGate()
    {
        var reads = new List<RemoteSlot>();
        var slots = new MemorySlots
        {
            FailRead = slot =>
            {
                Assert.True(Monitor.IsEntered(RemoteProxyStore.Gate));
                reads.Add(slot);
                return false;
            },
            FailWrite = (_, _) => throw new InvalidOperationException()
        };
        _ = new RemoteSettingsDraft(slots);
        Assert.Equal([RemoteSlot.Pending, RemoteSlot.Proxy, RemoteSlot.Ocr, RemoteSlot.OcrOne, RemoteSlot.OcrTwo,
            RemoteSlot.Translation, RemoteSlot.TranslationOne, RemoteSlot.TranslationTwo, RemoteSlot.Upload], reads);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(9)]
    public void CancelledOpeningStopsAfterTheCurrentReadAndNeverReturnsADraft(int cancelAt)
    {
        using var cancel = new CancellationTokenSource();
        if (cancelAt == 0) cancel.Cancel();
        int reads = 0;
        var slots = new MemorySlots
        {
            FailRead = _ =>
            {
                if (++reads == cancelAt) cancel.Cancel();
                return false;
            },
            FailWrite = (_, _) => throw new InvalidOperationException()
        };

        var error = Assert.Throws<OperationCanceledException>(() => new RemoteSettingsDraft(slots, cancel.Token));
        Assert.Equal(cancel.Token, error.CancellationToken);
        Assert.Equal(cancelAt, reads);
    }

    [Fact]
    public void CancelledUpdateConnectionSkipsRemainingMetadataReads()
    {
        using var source = new CancellationTokenSource();
        var reads = new List<RemoteSlot>();
        var slots = new MemorySlots
        {
            FailRead = slot => { reads.Add(slot); source.Cancel(); return false; }
        };
        Assert.Throws<OperationCanceledException>(() => RemoteProxyStore.Read(slots, source.Token));
        Assert.Throws<OperationCanceledException>(() => RemoteProxyStore.Read(slots, source.Token));
        Assert.Equal([RemoteSlot.Pending], reads);
    }

    [Fact]
    public void LegacyIsDirectAndCancelDiscardsDraft()
    {
        var slots = new MemorySlots();
        var draft = new RemoteSettingsDraft(slots);
        Assert.Equal(new RemoteProxy(), RemoteProxyStore.Read(slots));
        draft.Stage(draft.Selected(Translation.Kind), new("", Translation));
        Assert.True(draft.Changed);
        Assert.Empty(slots.Values);
        Assert.Null(new RemoteSettingsDraft(slots).Profile(Translation.Kind));
    }

    [Theory]
    [InlineData(ProxyOverride.Inherit)]
    [InlineData(ProxyOverride.Direct)]
    public void OnlyCustomUpdateRoutesNeedTheNewFormat(ProxyOverride choice)
    {
        const string legacy = """{"Version":1,"Mode":2,"Host":"127.0.0.1","Port":7890,"Ocr":0,"Translation":0,"Upload":1}""";
        var slots = new MemorySlots();
        slots.Values[RemoteSlot.Proxy] = legacy;
        var draft = new RemoteSettingsDraft(slots);
        Assert.Equal(Manual, draft.Proxy);
        Assert.Equal(ProxyMode.System, draft.Proxy.Resolve(draft.Proxy.Updates));
        var changed = Manual with { Updates = choice };
        Assert.Throws<IOException>(() => draft.Commit(changed, false, () => throw new IOException()));
        Assert.Equal(legacy, slots.Values[RemoteSlot.Proxy]);
        draft.Commit(changed, false, () => { });
        Assert.Equal(changed, RemoteProxyStore.Read(slots));
        var reopened = new RemoteSettingsDraft(slots);
        Assert.Equal(changed, reopened.Proxy);
        reopened.Commit(Manual, false, () => { });
        Assert.Equal(legacy, Assert.Single(slots.Values).Value);
    }

    [Theory]
    [InlineData(1, ",\"Updates\":1")]
    [InlineData(1, ",\"Updates\":null")]
    [InlineData(1, ",\"Updates\":2")]
    [InlineData(2, ",\"Updates\":2")]
    [InlineData(2, ",\"Updates\":\"1\"")]
    [InlineData(2, "")]
    [InlineData(2, ",\"Updates\":null")]
    [InlineData(2, ",\"Updates\":99")]
    [InlineData(2, ",\"Updates\":1,\"Updates\":0")]
    [InlineData(3, ",\"Updates\":1")]
    public void InconsistentUpdatePolicyPausesRequests(int version, string extra)
    {
        var slots = new MemorySlots();
        slots.Values[RemoteSlot.Proxy] =
            $$"""{"Version":{{version}},"Mode":0,"Host":"","Port":0,"Ocr":0,"Translation":0,"Upload":0{{extra}}}""";
        Assert.Throws<InvalidOperationException>(() => RemoteProxyStore.Read(slots));
        var draft = new RemoteSettingsDraft(slots);
        Assert.True(draft.NeedsReview);
        Assert.Throws<RemoteSaveException>(() => draft.Commit(Manual, false, () => Assert.Fail()));
        draft.Commit(Manual, true, () => { });
        Assert.Equal(Manual, RemoteProxyStore.Read(slots));
    }

    [Theory]
    [InlineData(ProxyOverride.System)]
    [InlineData(ProxyOverride.Direct)]
    [InlineData(ProxyOverride.Inherit)]
    public void SocksRequiresItsOwnVersionAndCanRevertToTheOriginalFormat(ProxyOverride updates)
    {
        var http = Manual with { Updates = updates };
        var socks = http with { Mode = ProxyMode.Socks5 };
        var original = RemoteProxyStore.Encode(http);
        var encoded = RemoteProxyStore.Encode(socks);
        Assert.Contains("\"Version\":3", encoded);
        Assert.Equal(socks, RemoteProxyStore.Decode(encoded));
        Assert.Equal(original, RemoteProxyStore.Encode(RemoteProxyStore.Decode(encoded) with { Mode = ProxyMode.Http }));
        Assert.Throws<InvalidDataException>(() => RemoteProxyStore.Decode(original.Replace("\"Mode\":2", "\"Mode\":3")));
        Assert.Throws<InvalidDataException>(() => RemoteProxyStore.Decode(encoded.Replace("\"Mode\":3", "\"Mode\":2")));
    }

    [Theory]
    [InlineData(ProxyMode.Http, ProxyOverride.System, "")]
    [InlineData(ProxyMode.Http, ProxyOverride.Inherit, "login")]
    [InlineData(ProxyMode.Socks5, ProxyOverride.Direct, "测试")]
    public void HttpsMetadataIsReversibleAndNeverWrittenOnCancelledOrFailedSave(
        ProxyMode mode, ProxyOverride updates, string user)
    {
        var old = Manual with { Mode = mode, Updates = updates };
        var next = old with { Mode = ProxyMode.Https, User = user };
        var slots = new MemorySlots();
        string original = slots.Values[RemoteSlot.Proxy] = RemoteProxyStore.Encode(old);
        var draft = new RemoteSettingsDraft(slots);
        Assert.Equal(old, draft.Proxy);
        Assert.Throws<IOException>(() => draft.Commit(next, false, () => throw new IOException()));
        Assert.Equal(original, Assert.Single(slots.Values).Value);
        draft.Commit(next, false, () => { });
        string encoded = Assert.Single(slots.Values).Value;
        Assert.Contains("\"Version\":4", encoded);
        Assert.DoesNotContain("password", encoded, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(next, RemoteProxyStore.Read(slots));
        new RemoteSettingsDraft(slots).Commit(old, false, () => { });
        Assert.Equal(original, Assert.Single(slots.Values).Value);
    }

    [Theory]
    [InlineData(1, 2, ",\"User\":null")]
    [InlineData(2, 2, ",\"Updates\":0,\"User\":\"hidden\"")]
    [InlineData(3, 3, ",\"Updates\":1,\"User\":\"\"")]
    [InlineData(3, 4, ",\"Updates\":1")]
    [InlineData(4, 3, ",\"Updates\":0,\"User\":\"\"")]
    [InlineData(4, 4, ",\"Updates\":1")]
    [InlineData(4, 4, ",\"Updates\":0,\"User\":null")]
    [InlineData(4, 4, ",\"Updates\":0,\"User\":\"\\ud800\"")]
    [InlineData(4, 4, ",\"Updates\":0,\"User\":\"login\",\"User\":\"\"")]
    [InlineData(4, 4, ",\"Updates\":0,\"User\":\"a:b\"")]
    [InlineData(4, 4, ",\"Updates\":0,\"User\":\"a\",\"Password\":\"hidden\"")]
    public void DamagedOrUnversionedAccountsDoNotBecomeAnonymous(int version, int mode, string extra)
    {
        var slots = new MemorySlots();
        slots.Values[RemoteSlot.Proxy] =
            $$"""{"Version":{{version}},"Mode":{{mode}},"Host":"proxy.invalid","Port":443,"Ocr":0,"Translation":0,"Upload":0{{extra}}}""";
        Assert.Throws<InvalidOperationException>(() => RemoteProxyStore.Read(slots));
        Assert.True(new RemoteSettingsDraft(slots).NeedsReview);
    }

    [Fact]
    public void RoundTripAndDeleteOneProfileWithoutLosingTheProxy()
    {
        var slots = new MemorySlots();
        var draft = new RemoteSettingsDraft(slots);
        draft.Stage(draft.Selected(Translation.Kind), new("", Translation));
        draft.Commit(Manual, false, () => { });
        Assert.Equal(Manual, RemoteProxyStore.Read(slots));
        var reopened = new RemoteSettingsDraft(slots);
        Assert.Equal(Translation, reopened.Profile(Translation.Kind));
        reopened.Stage(reopened.Selected(Translation.Kind), null);
        reopened.Commit(Manual, false, () => { });
        Assert.Equal(RemoteSlot.Proxy, Assert.Single(slots.Values).Key);
        Assert.Equal(Manual, RemoteProxyStore.Read(slots));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("{\"Version\":1,\"Mode\":0}")]
    [InlineData("{\"Version\":1,\"Mode\":0,\"Mode\":1,\"Host\":\"\",\"Port\":0,\"Ocr\":0,\"Translation\":0,\"Upload\":0}")]
    public void InvalidDataRequiresExplicitRecovery(string invalid)
    {
        var slots = new MemorySlots();
        slots.Values[RemoteSlot.Proxy] = invalid;
        Assert.Throws<InvalidOperationException>(() => RemoteProxyStore.Read(slots));
        var draft = new RemoteSettingsDraft(slots);
        Assert.True(draft.NeedsReview);
        Assert.Throws<RemoteSaveException>(() => draft.Commit(Manual, false, () => { }));
        draft.Commit(Manual, true, () => { });
        Assert.Equal(Manual, RemoteProxyStore.Read(slots));
    }

    [Fact]
    public void UnreadableStoreNeverDefaultsToDirectOrOverwritesIt()
    {
        var slots = new MemorySlots { FailRead = slot => slot == RemoteSlot.Proxy };
        Assert.Throws<InvalidOperationException>(() => RemoteProxyStore.Read(slots));
        var draft = new RemoteSettingsDraft(slots);
        Assert.True(draft.NetworkUnavailable);
        Assert.Throws<RemoteSaveException>(() => draft.Commit(Manual, true, () => { }));
        Assert.Empty(slots.Values);
    }

    [Fact]
    public void ConcurrentProfileSaveIsNotOverwritten()
    {
        var slots = new MemorySlots();
        var draft = new RemoteSettingsDraft(slots);
        draft.Stage(draft.Selected(Translation.Kind), new("", Translation));
        slots.Values[RemoteSlot.Translation] = (Translation with { Model = "changed" }).Encode(Translation.Kind);
        Assert.Throws<RemoteSaveException>(() => draft.Commit(Manual, false, () => Assert.Fail()));
        Assert.Equal("changed", new RemoteSettingsDraft(slots).Profile(Translation.Kind)?.Model);
        Assert.True(draft.Changed);
        Assert.False(slots.Values.ContainsKey(RemoteSlot.Pending));
    }

    [Fact]
    public void FailureWritingSecondSlotRestoresFirstAndLeavesDraftEditable()
    {
        var slots = new MemorySlots { FailWrite = (slot, _) => slot == RemoteSlot.Proxy };
        var draft = new RemoteSettingsDraft(slots);
        draft.Stage(draft.Selected(Translation.Kind), new("", Translation));
        Assert.Throws<RemoteSaveException>(() => draft.Commit(Manual, false, () => Assert.Fail()));
        Assert.Empty(slots.Values);
        Assert.True(draft.Changed);
    }

    [Fact]
    public void CaptureFileSaveFailureRestoresExistingAndMissingSlots()
    {
        var slots = new MemorySlots();
        slots.Values[RemoteSlot.Proxy] = RemoteProxyStore.Encode(Manual);
        var draft = new RemoteSettingsDraft(slots);
        draft.Stage(draft.Selected(Translation.Kind), new("", Translation));
        Assert.Throws<IOException>(() => draft.Commit(new(), false, () => throw new IOException()));
        Assert.Equal(Manual, RemoteProxyStore.Read(slots));
        Assert.Single(slots.Values);
    }

    [Fact]
    public void MarkerCleanupFailureReportsSavedStateAndKeepsSendingBlocked()
    {
        var slots = new MemorySlots { FailWrite = (slot, value) => slot == RemoteSlot.Pending && value == null };
        var draft = new RemoteSettingsDraft(slots);
        bool saved = false;
        var error = Assert.Throws<RemoteSaveException>(() => draft.Commit(Manual, false, () => saved = true));
        Assert.True(saved && error.Saved && error.RecoveryRequired);
        Assert.Throws<InvalidOperationException>(() => RemoteProxyStore.Read(slots));
        slots.FailWrite = (_, _) => false;
        var reopened = new RemoteSettingsDraft(slots);
        Assert.Equal(Manual, reopened.Proxy);
        Assert.True(reopened.NeedsReview);
        reopened.Commit(Manual, true, () => { });
        Assert.Equal(Manual, RemoteProxyStore.Read(slots));
    }

    [Fact]
    public void RollbackFailurePersistsAnInterlockUntilReviewed()
    {
        var slots = new MemorySlots { FailWrite = (slot, value) => slot == RemoteSlot.Translation && value == null };
        var draft = new RemoteSettingsDraft(slots);
        draft.Stage(draft.Selected(Translation.Kind), new("", Translation));
        Assert.True(Assert.Throws<RemoteSaveException>(() =>
            draft.Commit(Manual, false, () => throw new IOException())).RecoveryRequired);
        Assert.Throws<InvalidOperationException>(() => RemoteProxyStore.Read(slots));
        var reopened = new RemoteSettingsDraft(slots);
        Assert.True(reopened.NeedsReview);
        reopened.Commit(Manual, true, () => { });
        Assert.Equal(Manual, RemoteProxyStore.Read(slots));
    }
}
