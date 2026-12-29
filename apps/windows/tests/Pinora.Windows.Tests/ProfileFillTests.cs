using Pinora.App.Workflows;
using Xunit;

namespace Pinora.Windows.Tests;

public sealed class ProfileFillTests
{
    private const ServiceKind Ocr = ServiceKind.RemoteOcr, Translation = ServiceKind.RemoteTranslation;
    private const string Address = "https://example.invalid/v1";
    private static ProfileSlot Slot(ServiceKind kind, int number) => ProfileSlot.For(kind).Single(s => s.Number == number);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EmptyAddressOffersThisPurposeFirstAndNeverReplacesEnteredModels(bool ocr)
    {
        var kind = ocr ? Ocr : Translation;
        var other = ocr ? Translation : Ocr;
        var target = Slot(kind, 1);
        var slots = new LoadSlots();
        slots.Set(kind, 0, "", "primary");
        slots.Set(kind, 2, "备用", "second");
        slots.Set(other, 0, "", "other");
        const string alternate = "https://different.invalid/v2";
        var cross = Slot(other, 1);
        slots.Data[cross.Key] = cross.Encode(new("备用", new(other, alternate, "unrelated")));
        slots.Data[RemoteSlot.Upload] = new ServiceProfile(ServiceKind.MicroBin, Address, User: "private")
            .Encode(ServiceKind.MicroBin);
        var draft = new RemoteSettingsDraft(slots);
        slots.Reads.Clear();
        draft.Select(target);

        ProfileFill[] expected =
        [
            new(Slot(kind, 0), "", Address, "primary"),
            new(Slot(kind, 2), "备用", Address, "second"),
            new(Slot(other, 0), "", Address, null),
            new(cross, "备用", alternate, null)
        ];
        Assert.Equal(expected, ProfileFill.Choices(draft, target, " ", "\t"));
        Assert.Equal(expected.Select(item => item with { Model = null }), ProfileFill.Choices(draft, target, "", "manual"));
        Assert.Empty(ProfileFill.Choices(draft, target, Address, "manual"));
        Assert.Empty(ProfileFill.Choices(draft, Slot(kind, 0), "", ""));
        Assert.Same(target, draft.Selected(kind));
        Assert.False(draft.Changed);
        Assert.Empty(slots.Reads);
        Assert.Empty(slots.Writes);
    }

    [Theory]
    [InlineData(" https://EXAMPLE.invalid:443/v1/ ", "primary")]
    [InlineData("https://example.invalid:8443/v1", "alternate")]
    [InlineData("https://example.invalid:8444/v1", null)]
    [InlineData("https://other.invalid/v1", null)]
    [InlineData("https://example.invalid/V1", null)]
    [InlineData("https://example.invalid/v1/other", null)]
    [InlineData("http://example.invalid/v1", null)]
    [InlineData("https://example.invalid/v1/chat/completions", null)]
    public void OnlyModelsFromTheSamePurposeAndCanonicalEndpointMatch(string address, string? expected)
    {
        var slots = new LoadSlots();
        slots.Set(Ocr, 0, "", "primary");
        slots.Set(Translation, 0, "", "other-purpose");
        var draft = new RemoteSettingsDraft(slots);
        draft.Stage(Slot(Ocr, 1), new("alternate", new(Ocr, "https://example.invalid:8443/v1", "alternate")));

        var choices = ProfileFill.Choices(draft, Slot(Ocr, 2), address, " ");
        if (expected == null) Assert.Empty(choices);
        else
        {
            var choice = Assert.Single(choices);
            Assert.Null(choice.Address);
            Assert.Equal(expected, choice.Model);
        }
    }

    [Fact]
    public void DamagedDeniedAndDeletedSourcesDoNotHideHealthyProfiles()
    {
        var slots = new LoadSlots { Denied = RemoteSlot.OcrTwo };
        slots.Set(Ocr, 0, "", "healthy");
        slots.Data[RemoteSlot.OcrOne] = "{";
        slots.Set(Ocr, 2, "hidden", "unreadable");
        slots.Set(Translation, 1, "old", "deleted");
        var draft = new RemoteSettingsDraft(slots);
        draft.Stage(Slot(Translation, 1), null);
        var choice = Assert.Single(ProfileFill.Choices(draft, Slot(Translation, 0), "", ""));
        Assert.Equal(new ProfileFill(Slot(Ocr, 0), "", Address, null), choice);
        foreach (var target in new[] { Slot(Ocr, 1), Slot(Ocr, 2), Slot(ServiceKind.MicroBin, 0) })
            Assert.Empty(ProfileFill.Choices(draft, target, "", ""));
    }

    [Fact]
    public void PendingRecoverySuppressesOtherwiseValidSources()
    {
        var slots = new LoadSlots();
        slots.Set(Translation, 0, "", "source");
        slots.Data[RemoteSlot.Pending] = "review";
        Assert.Empty(ProfileFill.Choices(new RemoteSettingsDraft(slots), Slot(Translation, 1), "", ""));
        Assert.Empty(slots.Writes);
    }

    [Fact]
    public void FillingCopiesTheLatestDraftOnceWithoutSavingOrRereadingStorage()
    {
        var slots = new LoadSlots();
        slots.Set(Translation, 1, "saved", "old");
        var draft = new RemoteSettingsDraft(slots);
        slots.Reads.Clear();
        var source = Slot(Translation, 1);
        var target = Slot(Translation, 2);
        const string address = "https://draft.invalid/custom/";
        draft.Stage(source, new("edited", new(Translation, address, "new", Target: 5)));
        var fill = Assert.Single(ProfileFill.Choices(draft, target, "", ""));
        Assert.Equal(new ProfileFill(source, "edited", address, "new"), fill);
        Assert.Null(draft.Entry(target));

        draft.Stage(target, new("copy", new(Translation, fill.Address!, fill.Model!, Target: 1)));
        draft.Stage(source, null);
        Assert.Equal(new ProfileEntry("copy", new(Translation, address, "new", Target: 1)), draft.Entry(target));
        Assert.Empty(slots.Reads);
        Assert.Empty(slots.Writes);
    }
}
