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
        var capture = layout.Project();
        Assert.Equal(new[] { "cancel", "tools-toggle", "undo", "redo", "arrow", "rectangle", "drawing",
            "text", "number", "mosaic", "edit", "read", "file", "pin", "more", "magnifier", "output-options", "copy" },
            capture.Row);
        Assert.Equal(new[] { "save", "quick-save", "upload" }, capture.Groups.Single(g => g.Id == "file").Children);
        Assert.Contains("ellipse", capture.Groups.Single(g => g.Id == "drawing").Children);
        Assert.Equal(new[] { "options", "size", "scroll", "history" }, capture.Groups.Single(g => g.Id == "more").Children);
        Assert.Contains("more", layout.Project().Row);
    }

    [Fact]
    public void PromoteInterleaveRegroupAndReorderWithoutChangingToolIdentity()
    {
        var draft = ToolbarLayout.Default.Place("ellipse", null).Swap("ellipse", "drawing");
        {
            var view = draft.Project();
            Assert.Contains("ellipse", view.Primary);
            Assert.True(view.Row.ToList().IndexOf("ellipse") < view.Row.ToList().IndexOf("text"));
            Assert.DoesNotContain("ellipse", view.Groups.SelectMany(g => g.Children));
        }
        draft = draft.Place("ellipse", "file").Swap("ellipse", "quick-save");
        {
            var view = draft.Project();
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
    public void EmptyMenusAreValidTargetsAndMixedSlotsSurviveRepeatedEdits()
    {
        var draft = ToolbarLayout.Default.Place("save", null).Place("quick-save", null).Place("upload", null);
        Assert.DoesNotContain("file", draft.Project().Row);
        draft = draft.Place("ellipse", "file").Place("history", "file").Place("arrow", "file");
        draft = draft.Swap("ellipse", "arrow").Swap("text", "region");
        Assert.Equal(new[] { "arrow", "history", "ellipse" },
            draft.Project().Groups.Single(g => g.Id == "file").Children);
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
            .Swap("copy", "file").Swap("text", "line").Place("ExportStyle", null));
        Assert.Equal(ToolbarLayout.Default, ToolbarLayout.Normalize(input with { Version = 3 }));
        Assert.Equal(ToolbarLayout.Default, ToolbarLayout.Normalize(input with { Primary = null! }));
        Assert.Equal(ToolbarLayout.Default, ToolbarLayout.Normalize(input with { Secondary = new string('a', 513) }));
    }

    [Fact]
    public void ProjectionIsLosslessThroughEveryTransferAndCompactRescue()
    {
        const string anchors = "cancel,tools-toggle,magnifier,output-options,copy";
        var expected = ToolbarRegistry.Commands.Select(c => c.Id).Order().ToArray();
        var layout = ToolbarLayout.Default;
        foreach (var destination in ToolbarRegistry.Groups.Cast<string?>().Append(null))
        foreach (var command in ToolbarRegistry.Commands)
        {
            var changed = layout.Place(command.Id, destination);
            if (command.Fixed) Assert.Equal(layout, changed);
            layout = changed;
            Assert.Equal(layout, ToolbarLayout.Normalize(layout));
            var wide = layout.Project();
            Assert.Equal(anchors.Split(','), wide.Fixed);
            var all = wide.Primary.Concat(wide.Groups.SelectMany(g => g.Children)).Concat(wide.Fixed);
            Assert.Equal(expected, all.Order());
            Assert.Equal(wide.Row.Count, wide.Row.Distinct().Count());
            var flat = wide.Row.Except(wide.Fixed).SelectMany(id =>
                wide.Groups.FirstOrDefault(g => g.Id == id)?.Children ?? new[] { id });
            var narrow = layout.Project(compact: true);
            Assert.Equal(flat, narrow.Groups.SelectMany(g => g.Children));
            Assert.Equal(wide.Fixed, narrow.Fixed);
            Assert.Equal(new[] { "rescue" }, narrow.Row.Except(narrow.Fixed));
        }
        Assert.Empty(layout.Project().Groups);
    }
}
