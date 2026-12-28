using Pinora.Core;
using Xunit;

namespace Pinora.Core.Tests;

public sealed class ToolbarLayoutTests
{
    [Fact]
    public void DefaultsGroupRelatedToolsAndExposeFastTextAndNumber()
    {
        var layout = ToolbarLayout.Default;
        Assert.Equal(layout, ToolbarLayout.Normalize(layout));
        var capture = layout.Project(ToolbarSurface.Capture, history: false);
        Assert.Equal(new[] { "pin", "drawing", "text", "number", "edit", "read", "file", "region", "magnifier", "copy" },
            capture.Row);
        Assert.Equal(new[] { "save", "quick-save", "upload" }, capture.Groups.Single(g => g.Id == "file").Children);
        Assert.Contains("ellipse", capture.Groups.Single(g => g.Id == "drawing").Children);
        Assert.DoesNotContain("history", capture.Groups.SelectMany(g => g.Children));
        Assert.Contains("more", layout.Project(ToolbarSurface.Capture).Row);
    }

    [Fact]
    public void PromoteInterleaveRegroupAndReorderWithoutChangingToolIdentity()
    {
        var draft = ToolbarLayout.Default.Place("ellipse", null).Swap("ellipse", "drawing");
        foreach (var surface in Enum.GetValues<ToolbarSurface>())
        {
            var view = draft.Project(surface);
            Assert.Contains("ellipse", view.Primary);
            Assert.True(view.Row.ToList().IndexOf("ellipse") < view.Row.ToList().IndexOf("text"));
            Assert.DoesNotContain("ellipse", view.Groups.SelectMany(g => g.Children));
        }
        draft = draft.Place("ellipse", "file").Swap("ellipse", "quick-save");
        foreach (var surface in Enum.GetValues<ToolbarSurface>())
        {
            var view = draft.Project(surface);
            Assert.Equal(new[] { "save", "ellipse", "upload", "quick-save" },
                view.Groups.Single(g => g.Id == "file").Children);
            Assert.DoesNotContain("ellipse", view.Primary);
        }
        Assert.Equal("file", draft.GroupOf("ellipse"));
        Assert.Equal("Ellipse", ToolbarRegistry.DrawingName("ellipse"));
        Assert.Equal(draft, draft.Place("ellipse", "file").Swap("ellipse", "ocr"));
        Assert.Equal("drawing", ToolbarLayout.Default.GroupOf("ellipse"));
    }

    [Fact]
    public void EmptyMenusAreValidTargetsAndFilteredSlotsSurviveRepeatedEdits()
    {
        var draft = ToolbarLayout.Default.Place("save", null).Place("quick-save", null).Place("upload", null);
        Assert.DoesNotContain("file", draft.Project(ToolbarSurface.Inline).Row);
        draft = draft.Place("ellipse", "file").Place("history", "file").Place("arrow", "file");
        draft = draft.Swap("ellipse", "arrow").Swap("text", "region");
        Assert.Equal(new[] { "arrow", "ellipse" },
            draft.Project(ToolbarSurface.Pin).Groups.Single(g => g.Id == "file").Children);
        Assert.Equal(new[] { "arrow", "history", "ellipse" },
            draft.Project(ToolbarSurface.Capture).Groups.Single(g => g.Id == "file").Children);
        Assert.Equal(draft, ToolbarLayout.Normalize(draft));
    }

    [Fact]
    public void RejectUnknownNestedDuplicateAndFixedPlacements()
    {
        var input = new ToolbarLayout("unknown,scan,copy,scan,file,file", "more/scan,file/ellipse,drawing/ellipse," +
            "drawing/Arrow,edit/file,file/copy,retired/undo,more///,bad,more/", Version: 2);
        var result = ToolbarLayout.Normalize(input);
        Assert.StartsWith("scan,file,", result.Primary);
        Assert.StartsWith("file/ellipse,", result.Secondary);
        Assert.Equal(result, ToolbarLayout.Normalize(result));
        Assert.Equal(result, result.Place("copy", "file").Place("file", "edit").Place("arrow", "bad")
            .Swap("copy", "file").Swap("text", "arrow").Place("ExportStyle", null));
        Assert.Equal(ToolbarLayout.Default, ToolbarLayout.Normalize(input with { Version = 3 }));
        Assert.Equal(ToolbarLayout.Default, ToolbarLayout.Normalize(input with { Primary = null! }));
        Assert.Equal(ToolbarLayout.Default, ToolbarLayout.Normalize(input with { Secondary = new string('a', 513) }));
    }

    [Theory]
    [InlineData(ToolbarSurface.Capture, "magnifier,copy")]
    [InlineData(ToolbarSurface.Inline, "cancel,tools-toggle,output-options,copy")]
    [InlineData(ToolbarSurface.Editor, "cancel,output-options,copy")]
    [InlineData(ToolbarSurface.Pin, "cancel,tools-toggle,copy,apply-to-pin")]
    public void ProjectionIsLosslessThroughEveryTransferAndCompactRescue(ToolbarSurface surface, string anchors)
    {
        var expected = ToolbarRegistry.Commands.Where(c => c.Supports(surface)).Select(c => c.Id).Order().ToArray();
        var layout = ToolbarLayout.Default;
        foreach (var destination in ToolbarRegistry.Groups.Cast<string?>().Append(null))
        foreach (var command in ToolbarRegistry.Commands)
        {
            var changed = layout.Place(command.Id, destination);
            if (command.Fixed) Assert.Equal(layout, changed);
            layout = changed;
            Assert.Equal(layout, ToolbarLayout.Normalize(layout));
            var wide = layout.Project(surface);
            Assert.Equal(anchors.Split(','), wide.Fixed);
            var all = wide.Primary.Concat(wide.Groups.SelectMany(g => g.Children)).Concat(wide.Fixed);
            Assert.Equal(expected, all.Order());
            Assert.Equal(wide.Row.Count, wide.Row.Distinct().Count());
            var flat = wide.Row.Except(wide.Fixed).SelectMany(id =>
                wide.Groups.FirstOrDefault(g => g.Id == id)?.Children ?? new[] { id });
            var narrow = layout.Project(surface, compact: true);
            Assert.Equal(flat, narrow.Groups.SelectMany(g => g.Children));
            Assert.Equal(wide.Fixed, narrow.Fixed);
            Assert.Equal(new[] { "rescue" }, narrow.Row.Except(narrow.Fixed));
        }
        Assert.Empty(layout.Project(surface).Groups);
    }
}
