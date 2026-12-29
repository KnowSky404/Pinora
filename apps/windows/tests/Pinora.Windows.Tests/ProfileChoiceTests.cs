using System.IO;
using System.Text.Json;
using Pinora.App.Workflows;
using Xunit;

namespace Pinora.Windows.Tests;

internal sealed class LoadSlots : IRemoteSlots
{
    internal readonly Dictionary<RemoteSlot, string?> Data = [];
    internal readonly List<RemoteSlot> Reads = [];
    internal readonly List<RemoteSlot> Writes = [];
    internal RemoteSlot? Denied { get; set; }
    internal Action? OnRead { get; set; }

    internal void Set(ServiceKind kind, int number, string name, string model)
    {
        var slot = ProfileSlot.For(kind).Single(slot => slot.Number == number);
        Data[slot.Key] = slot.Encode(new(name, new(kind, "https://example.invalid/v1", model,
            Target: kind == ServiceKind.RemoteTranslation ? 2 : 0)));
    }

    public string? Read(RemoteSlot slot)
    {
        Assert.True(Monitor.IsEntered(RemoteProxyStore.Gate));
        Reads.Add(slot);
        OnRead?.Invoke();
        if (slot == Denied) throw new UnauthorizedAccessException();
        return Data.GetValueOrDefault(slot);
    }

    public void Write(RemoteSlot slot, string? value)
    {
        Assert.True(Monitor.IsEntered(RemoteProxyStore.Gate));
        Writes.Add(slot);
        Data[slot] = value;
    }
}

public sealed class ProfileChoiceTests
{
    private const ServiceKind Ocr = ServiceKind.RemoteOcr;

    [Theory]
    [InlineData("""{"Kind":3,"Address":"https://example.invalid","AutoCopy":false,"AutoCopy":true}""")]
    [InlineData("""{"Kind":3,"Address":"https://one.invalid","Address":"https://two.invalid"}""")]
    [InlineData("""{"Kind":3,"Address":"https://example.invalid","User":"one","\u0055ser":"two"}""")]
    [InlineData("""{"Kind":3,"Address":"https://example.invalid","User":null}""")]
    public void DamagedSharingFieldsNeverBecomeAnAvailableChoice(string json)
    {
        var slots = new LoadSlots();
        slots.Data[RemoteSlot.Upload] = json;
        var choice = Assert.Single(ProfileChoice.Read(ServiceKind.MicroBin, slots));
        Assert.False(choice.Available);
        Assert.Throws<InvalidDataException>(() => choice.Verify(slots));
        Assert.Equal(json, slots.Data[RemoteSlot.Upload]);
        Assert.Empty(slots.Writes);
    }

    [Fact]
    public void LegacyProfilesMayOmitOptionalValuesButMustSpecifyTheirPurpose()
    {
        const string local = """{"Kind":0,"Model":"text","Port":11434}""";
        var profile = new ServiceProfile(ServiceKind.LocalTranslation, Model: "text", Port: 11434);
        Assert.Equal(profile, ServiceProfile.Decode(profile.Kind, local));
        Assert.Throws<JsonException>(() =>
            ServiceProfile.Decode(profile.Kind, """{"Model":"text","Port":11434}"""));
        var slots = new LoadSlots();
        slots.Data[RemoteSlot.Upload] = """{"Kind":3,"Address":"https://example.invalid"}""";
        var share = Assert.Single(ProfileChoice.Read(ServiceKind.MicroBin, slots)).Verify(slots);
        Assert.False(share.AutoCopy);
        Assert.Equal("", share.User);
        Assert.Empty(slots.Writes);
    }

    [Fact]
    public void StrictProfilesKeepTheExistingDefaultSlotEncoding()
    {
        ServiceProfile[] profiles = [
            new(ServiceKind.LocalTranslation, Model: "text", Port: 11434),
            new(ServiceKind.RemoteTranslation, "https://example.invalid/v1", "text", Target: 1),
            new(ServiceKind.RemoteOcr, "https://example.invalid/v1", "视觉"),
            new(ServiceKind.MicroBin, "https://example.invalid", User: "user", AutoCopy: true)
        ];
        foreach (var profile in profiles)
        {
            string previous = JsonSerializer.Serialize(profile);
            Assert.Equal(previous, profile.Encode(profile.Kind));
            Assert.Equal(profile, ServiceProfile.Decode(profile.Kind, previous));
        }
    }

    [Fact]
    public void LoadReadsOnlyThisPurposeThenRechecksOnlyTheSelectedSlot()
    {
        var slots = new LoadSlots();
        slots.Set(Ocr, 0, "", "first");
        slots.Set(Ocr, 2, "备用", "second");
        slots.Set(ServiceKind.RemoteTranslation, 1, "备用", "unrelated");
        var choices = ProfileChoice.Read(Ocr, slots);
        Assert.Equal([RemoteSlot.Pending, RemoteSlot.Ocr, RemoteSlot.OcrOne, RemoteSlot.OcrTwo], slots.Reads);
        Assert.Equal(["", "备用"], choices.Select(choice => choice.Name));
        slots.Reads.Clear();
        Assert.Equal("second", choices[1].Verify(slots).Model);
        Assert.Equal([RemoteSlot.Pending, RemoteSlot.OcrTwo], slots.Reads);
        Assert.Empty(slots.Writes);
    }

    [Fact]
    public void CorruptOrDeniedSlotsStayUnavailableWithoutHidingHealthyOnes()
    {
        var slots = new LoadSlots { Denied = RemoteSlot.OcrOne };
        slots.Data[RemoteSlot.Ocr] = "{";
        slots.Set(Ocr, 2, "spare", "healthy");
        var choices = ProfileChoice.Read(Ocr, slots);
        Assert.Equal([false, false, true], choices.Select(choice => choice.Available));
        Assert.Throws<InvalidDataException>(() => choices[0].Verify(slots));
        Assert.Equal("healthy", choices[2].Verify(slots).Model);
        Assert.Empty(slots.Writes);
    }

    [Fact]
    public void LostChangedOrInterruptedSelectionNeverFallsBackToDefault()
    {
        var slots = new LoadSlots();
        slots.Set(Ocr, 0, "", "default");
        slots.Set(Ocr, 1, "one", "alternate");
        var selected = ProfileChoice.Read(Ocr, slots)[1];
        slots.Set(Ocr, 1, "renamed", "alternate");
        Assert.Throws<InvalidDataException>(() => selected.Verify(slots));
        slots.Data.Remove(RemoteSlot.OcrOne);
        Assert.Throws<InvalidDataException>(() => selected.Verify(slots));
        slots.Set(Ocr, 1, "one", "alternate");
        slots.Data[RemoteSlot.Pending] = "review";
        Assert.Throws<InvalidDataException>(() => selected.Verify(slots));
        slots.Reads.Clear();
        Assert.Throws<InvalidDataException>(() => ProfileChoice.Read(Ocr, slots));
        Assert.Equal([RemoteSlot.Pending], slots.Reads);
        Assert.Empty(slots.Writes);
    }

    [Fact]
    public void CannotDeleteUnreadableDefault()
    {
        var slots = new LoadSlots { Denied = RemoteSlot.Ocr };
        slots.Set(Ocr, 0, "", "saved");
        Assert.Throws<UnauthorizedAccessException>(() => ProfileChoice.ReadDefault(Ocr, slots));
        Assert.Empty(slots.Writes);
    }

    [Fact]
    public void DefaultChangeOrPermissionLossDuringConsentCancelsWriting()
    {
        var slots = new LoadSlots();
        slots.Set(Ocr, 0, "", "saved");
        var pending = ProfileChoice.ReadDefault(Ocr, slots);
        slots.Denied = RemoteSlot.Ocr;
        Assert.Throws<UnauthorizedAccessException>(() => pending.WriteDefault(null, slots));
        slots.Denied = null;
        slots.Set(Ocr, 0, "", "changed");
        Assert.Throws<InvalidDataException>(() => pending.WriteDefault(null, slots));
        Assert.Empty(slots.Writes);
    }

    [Fact]
    public void ExplicitDefaultRepairPreservesNamedProfilesAndThePendingMarker()
    {
        var slots = new LoadSlots();
        slots.Data[RemoteSlot.Pending] = "review";
        slots.Data[RemoteSlot.Translation] = "{";
        slots.Set(ServiceKind.RemoteTranslation, 1, "one", "alternate");
        string? original = slots.Data[RemoteSlot.TranslationOne];
        string json = new ServiceProfile(ServiceKind.RemoteTranslation, "https://example.invalid/", "model")
            .Encode(ServiceKind.RemoteTranslation);
        ProfileChoice.ReadDefault(ServiceKind.RemoteTranslation, slots).WriteDefault(json, slots);
        Assert.Equal(json, slots.Data[RemoteSlot.Translation]);
        ProfileChoice.ReadDefault(ServiceKind.RemoteTranslation, slots).WriteDefault(null, slots);
        Assert.Null(slots.Data[RemoteSlot.Translation]);
        Assert.Equal([RemoteSlot.Translation, RemoteSlot.Translation], slots.Writes);
        Assert.Equal(original, slots.Data[RemoteSlot.TranslationOne]);
        Assert.Equal("review", slots.Data[RemoteSlot.Pending]);
    }
}
