namespace Pinora.Core;

public readonly record struct AnnotationHistoryState(bool LayerCanUndo, bool LayerCanRedo, bool HasPolylineDraft)
{
    public bool CanUndo => LayerCanUndo || HasPolylineDraft;
    public bool CanRedo => LayerCanRedo && !HasPolylineDraft;
}
