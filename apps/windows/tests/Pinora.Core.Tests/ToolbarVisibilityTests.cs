using Pinora.Core;
using Xunit;

namespace Pinora.Core.Tests;

public sealed class ToolbarVisibilityTests
{
    [Fact]
    public void HidingAMenuPreservesPlacementAndChildPreferencesAcrossBothModes()
    {
        var original = ToolbarLayout.Default.Place("ellipse", "file").Swap("save", "ellipse");
        var draft = original.SetHidden("arrow", true).SetHidden("file", true).SetHidden("upload", true);
        Assert.False(draft.IsHidden("ellipse"));
        Assert.Equal("file", draft.GroupOf("ellipse"));
        Assert.Equal(original.Project().Row, draft.Project(includeHidden: true).Row);
        Assert.Equal(new[] { "ellipse", "quick-save", "upload", "save" },
            draft.Project(includeHidden: true).Groups.Single(g => g.Id == "file").Children);
        foreach (bool compact in new[] { true, false })
        {
            var view = draft.Project(compact);
            Assert.DoesNotContain("file", view.Row);
            Assert.DoesNotContain("arrow", view.Row);
            Assert.Empty(view.Groups.SelectMany(g => g.Children)
                .Intersect(["ellipse", "quick-save", "upload", "save", "arrow"]));
        }
        var restored = draft.SetHidden("file", false);
        Assert.Equal(new[] { "ellipse", "quick-save", "save" },
            restored.Project().Groups.Single(g => g.Id == "file").Children);
        Assert.Equal(original, restored.SetHidden("upload", false).SetHidden("arrow", false));
        Assert.Contains("ellipse", draft.Place("ellipse", null).Project().Primary);
        Assert.DoesNotContain("upload", draft.Place("upload", null).Project().Primary);
    }

    [Fact]
    public void AllOptionalItemsCanDisappearWithoutAnEmptyOverflowOrAMissingExit()
    {
        var draft = ToolbarLayout.Default;
        foreach (string id in ToolbarRegistry.Commands.Select(c => c.Id).Concat(ToolbarRegistry.Groups))
            draft = draft.SetHidden(id, true);
        foreach (bool compact in new[] { true, false })
        {
            Assert.Equal(new[] { "cancel", "copy" }, draft.Project(compact).Row);
            Assert.Empty(draft.Project(compact).Groups);
        }
        Assert.True(draft.IsHidden("tools-toggle"));
        Assert.False(draft.IsHidden("cancel"));
        Assert.False(draft.IsHidden("copy"));
        Assert.Empty(draft.Project(includeHidden: true).Groups.Single(g => g.Id == "region").Children);
        var group = draft.SetHidden("read", false);
        Assert.DoesNotContain("read", group.Project().Row);
        Assert.Equal("ocr", Assert.Single(Assert.Single(group.SetHidden("ocr", false).Project().Groups).Children));
    }

    [Fact]
    public void RestoreSurvivesExplicitSaveStyleUpdatesAndOrderChanges()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            string file = Path.Combine(folder.FullName, "capture.json");
            var draft = ToolbarLayout.Default.SetHidden("save", true).SetHidden("text", true)
                .Swap("text", "number").Place("save", "more");
            new CapturePreferences { RememberStyles = true, ToolbarLayout = draft }.Save(file);
            var saved = CapturePreferences.Read(file);
            Assert.Equal(draft, saved.EffectiveToolbar);
            saved.SaveStyles(file, new() { ["Text"] = new(3) });
            var reread = CapturePreferences.Read(file);
            Assert.Equal(draft, reread.EffectiveToolbar);
            var restored = reread.EffectiveToolbar.SetHidden("text", false).SetHidden("save", false);
            Assert.Equal(ToolbarLayout.Default.Swap("number", "text").Place("save", "more"), restored);
            (reread with { ToolbarLayout = restored }).Save(file);
            Assert.DoesNotContain("\"hidden\"", File.ReadAllText(file));
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public void UnknownDuplicateAndProtectedIdsCannotHideActionsOrReplaceCustomOrder()
    {
        var custom = ToolbarLayout.Default.Swap("text", "file");
        Assert.Equal(custom.SetHidden("text", true).SetHidden("file", true),
            ToolbarLayout.Normalize(custom with { Hidden = "text,copy,file,text,,cancel,rescue,retired" }));
        Assert.Equal(custom, ToolbarLayout.Normalize(custom with { Hidden = new string('x', 513) }));
        Assert.Equal(custom, custom.SetHidden("bogus", true).SetHidden("copy", true));
    }
}
