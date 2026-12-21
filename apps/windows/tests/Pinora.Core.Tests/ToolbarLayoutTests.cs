using Pinora.Core;
using Xunit;

namespace Pinora.Core.Tests;

public sealed class ToolbarLayoutTests
{
    [Fact]
    public void AlphaDefaultsRetainEachSurfaceOrderUntilCommonCommandsAreEdited()
    {
        var original = ToolbarLayout.Default;
        Assert.Equal(new[] { "ocr", "quick-save", "scan", "scroll", "upload", "size", "history" },
            original.Project(ToolbarSurface.Capture).Primary);
        foreach (var surface in new[] { ToolbarSurface.Inline, ToolbarSurface.Pin, ToolbarSurface.Editor })
        {
            Assert.Equal(new[] { "undo", "redo", "options", "ocr", "upload", "scan", "quick-save" },
                original.Move("arrow", 1).Project(surface).Primary.Take(7));
            var edited = original.Move("quick-save", 1).Move("quick-save", -1);
            Assert.Equal(new[] { "ocr", "quick-save", "scan", "upload" },
                edited.Project(surface).Primary.Skip(3).Take(4));
        }
    }

    [Fact]
    public void TransferAppendsWithinSegmentAndReorderingCannotCrossItsBoundary()
    {
        var saved = ToolbarLayout.Default.Move("arrow", 1);
        var draft = saved.Toggle("scan").Toggle("ocr").Toggle("rectangle").Toggle("arrow");
        Assert.Equal("scan,ocr,rectangle,arrow", draft.Secondary);
        Assert.Equal(draft, draft.Move("ocr", 1));
        draft = draft.Move("ocr", -1).Move("arrow", -1).MoveGroup("drawing", -1);
        Assert.Equal("ocr,scan,arrow,rectangle", draft.Secondary);
        Assert.Equal("read,file,region,drawing,edit,more", draft.Groups);
        var promoted = draft.Toggle("ocr").Toggle("arrow");
        Assert.Equal("ocr", promoted.Project(ToolbarSurface.Capture).Primary.Last());
        Assert.Equal("arrow", promoted.Project(ToolbarSurface.Pin).Primary.Last());
        Assert.Equal(promoted, promoted.Move("ocr", 1));
        Assert.Equal(promoted, promoted.Move("undo", -1));
        Assert.Equal(promoted, promoted.MoveGroup("more", 1));
        // Reset replaces the draft only. Cancel discards it and leaves the saved value untouched.
        draft = ToolbarLayout.Default;
        Assert.Equal("arrow", draft.Project(ToolbarSurface.Editor).Primary[7]);
        Assert.Equal("rectangle", saved.Project(ToolbarSurface.Editor).Primary[7]);
        Assert.Empty(saved.Secondary);
    }

    [Fact]
    public void SecondaryTriggersAndChildrenAreOrderedIndependently()
    {
        var draft = ToolbarLayout.Default.Toggle("ocr").Toggle("scan").Toggle("upload")
            .MoveGroup("file", -1).Move("scan", -1);
        var groups = draft.Project(ToolbarSurface.Inline).Groups;
        Assert.Equal(new[] { "file", "read" }, groups.Select(g => g.Id));
        Assert.Equal(new[] { "scan", "ocr" }, groups[1].Children);
        Assert.Equal("upload,scan,ocr", draft.Secondary);
        Assert.Equal(draft, ToolbarLayout.Normalize(draft));
    }

    [Fact]
    public void NormalizationBoundsAndDeduplicatesWithoutAdmittingLegacyOrFixedIds()
    {
        var input = new ToolbarLayout("unknown,scan,copy,scan,ExportStyle", "scan,Arrow,arrow,save,arrow",
            "more,unknown,more");
        var result = ToolbarLayout.Normalize(input);
        Assert.Equal("arrow", result.Secondary);
        Assert.Equal("more,read,file,region,edit,drawing", result.Groups);
        Assert.Equal("scan", result.Project(ToolbarSurface.Capture).Primary.First());
        Assert.Equal(result, ToolbarLayout.Normalize(result));
        Assert.Equal(result, result.Toggle("ExportStyle").Move("copy", 1).MoveGroup("invalid", -1));
        Assert.Equal(ToolbarLayout.Default, ToolbarLayout.Normalize(input with { Version = 2 }));
        Assert.Equal(ToolbarLayout.Default, ToolbarLayout.Normalize(input with { Groups = null! }));
        Assert.Equal(ToolbarLayout.Default,
            ToolbarLayout.Normalize(input with { Secondary = new string('a', ToolbarLayout.MaxLength + 1) }));
    }

    [Theory]
    [InlineData(ToolbarSurface.Capture, "pin,save,copy,annotate,magnifier")]
    [InlineData(ToolbarSurface.Inline, "cancel,tools-toggle,output-options,pin,save,copy")]
    [InlineData(ToolbarSurface.Editor, "output-options,cancel,pin,save,copy")]
    [InlineData(ToolbarSurface.Pin, "cancel,tools-toggle,save,copy,apply-to-pin")]
    public void EverySupportedCommandAppearsOnceEvenWhenEverythingIsDemoted(ToolbarSurface surface, string anchors)
    {
        var expected = ToolbarRegistry.Commands.Where(c => c.Supports(surface)).Select(c => c.Id).Order().ToArray();
        var layout = ToolbarLayout.Default;
        foreach (var command in ToolbarRegistry.Commands)
        {
            var changed = layout.Toggle(command.Id);
            if (command.Fixed) Assert.Equal(layout, changed);
            layout = changed;
            foreach (bool compact in new[] { true, false })
            {
                var view = layout.Project(surface, compact);
                Assert.Equal(anchors.Split(','), view.Fixed);
                var all = view.Primary.Concat(view.Groups.SelectMany(g => g.Children))
                    .Concat(view.Fixed).Concat(view.Rescue);
                Assert.Equal(expected, all.Order());
                foreach (var group in view.Groups)
                    Assert.All(group.Children, id => Assert.Equal(group.Id, ToolbarRegistry.Get(id).Group));
            }
        }
        Assert.Empty(layout.Project(surface).Primary);
    }

    [Fact]
    public void CompactAnnotationKeepsInterleavedPrimaryCategoriesAheadOfSecondaryItems()
    {
        var layout = ToolbarLayout.Default.Toggle("arrow").Toggle("redo").MoveGroup("drawing", -1);
        var wide = layout.Project(ToolbarSurface.Inline);
        var compact = layout.Project(ToolbarSurface.Inline, compact: true);
        Assert.Equal(wide.Primary.Concat(new[] { "arrow", "redo" }),
            compact.Groups.SelectMany(group => group.Children));
    }

    [Fact]
    public void CompactRescuePreservesOrderAndDoesNotPersistAvailability()
    {
        var layout = ToolbarLayout.Default.Toggle("scan").Toggle("upload").MoveGroup("file", -1)
            .Move("quick-save", -1);
        var compact = layout.Project(ToolbarSurface.Capture, compact: true, history: false, magnifier: false);
        Assert.Equal("quick-save", Assert.Single(compact.Primary));
        Assert.Equal(new[] { "ocr", "scroll", "size", "upload", "scan" }, compact.Rescue);
        Assert.Empty(compact.Groups);
        Assert.DoesNotContain("magnifier", compact.Fixed);
        var wide = layout.Project(ToolbarSurface.Capture);
        Assert.Contains("history", wide.Primary);
        Assert.Contains("magnifier", wide.Fixed);
        Assert.Empty(wide.Rescue);
        Assert.Equal(new[] { "file", "read" }, wide.Groups.Select(g => g.Id));
    }
}
