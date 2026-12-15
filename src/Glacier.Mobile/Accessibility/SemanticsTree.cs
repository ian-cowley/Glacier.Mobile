namespace Glacier.Mobile.Accessibility;

using System;
using System.Collections.Generic;
using Glacier.Mobile.UI;

/// <summary>
/// Semantic accessibility role mapped to Android TalkBack (<c>AccessibilityNodeInfo</c>)
/// and iOS VoiceOver (<c>UIAccessibilityTraits</c>).
/// </summary>
public enum SemanticsRole : byte
{
    None = 0,
    Header = 1,
    Text = 2,
    Button = 3,
    TextField = 4,
    Switch = 5,
    CheckBox = 6,
    Slider = 7,
    ProgressBar = 8,
    Image = 9,
    List = 10,
    Tab = 11,
    Dialog = 12
}

[Flags]
public enum SemanticsFlags : uint
{
    None = 0,
    Enabled = 1 << 0,
    Focusable = 1 << 1,
    Focused = 1 << 2,
    Checked = 1 << 3,
    Selected = 1 << 4,
    Editable = 1 << 5,
    Scrollable = 1 << 6,
    Hidden = 1 << 7,
    Password = 1 << 8
}

[Flags]
public enum SemanticsActions : uint
{
    None = 0,
    Tap = 1 << 0,
    LongPress = 1 << 1,
    ScrollForward = 1 << 2,
    ScrollBackward = 1 << 3,
    Increase = 1 << 4,
    Decrease = 1 << 5,
    Focus = 1 << 6,
    SetText = 1 << 7
}

public readonly record struct SemanticsBounds(float X, float Y, float Width, float Height);

/// <summary>
/// Immutable snapshot of a single accessible UI node in screen coordinates.
/// </summary>
public sealed record SemanticsNode(
    int Id,
    int ParentId,
    SemanticsRole Role,
    string Label,
    string Value,
    string Hint,
    SemanticsFlags Flags,
    SemanticsActions Actions,
    SemanticsBounds Bounds,
    int SelectionStart = -1,
    int SelectionEnd = -1);

/// <summary>
/// Retained accessibility tree snapshot exported from <see cref="MobileView"/> hierarchies
/// for TalkBack (<c>AccessibilityNodeProvider</c>) and VoiceOver (<c>UIAccessibilityContainer</c>).
/// </summary>
public sealed class SemanticsTree
{
    public IReadOnlyList<SemanticsNode> Nodes { get; }

    public SemanticsTree(IReadOnlyList<SemanticsNode> nodes)
    {
        Nodes = nodes ?? throw new ArgumentNullException(nameof(nodes));
    }

    public SemanticsNode? HitTest(float x, float y)
    {
        for (int i = Nodes.Count - 1; i >= 0; i--)
        {
            var n = Nodes[i];
            if ((n.Flags & SemanticsFlags.Hidden) != 0 || n.Role == SemanticsRole.None)
                continue;

            var b = n.Bounds;
            if (x >= b.X && x <= b.X + b.Width && y >= b.Y && y <= b.Y + b.Height)
                return n;
        }
        return null;
    }
}

/// <summary>
/// Reusable builder collecting <see cref="SemanticsNode"/> snapshots without per-node reflection.
/// </summary>
public sealed class SemanticsTreeBuilder
{
    private readonly List<SemanticsNode> _nodes = new(32);
    private int _nextId = 1;

    public void Clear()
    {
        _nodes.Clear();
        _nextId = 1;
    }

    public int AddNode(
        int parentId,
        SemanticsRole role,
        string label,
        string value,
        string hint,
        SemanticsFlags flags,
        SemanticsActions actions,
        SemanticsBounds bounds,
        int selectionStart = -1,
        int selectionEnd = -1)
    {
        int id = _nextId++;
        _nodes.Add(new SemanticsNode(id, parentId, role, label, value, hint, flags, actions, bounds, selectionStart, selectionEnd));
        return id;
    }

    public SemanticsTree Build() => new([.. _nodes]);
}

/// <summary>
/// Platform accessibility bridge contract projecting <see cref="SemanticsTree"/> updates
/// to Android TalkBack or iOS VoiceOver.
/// </summary>
public interface ISemanticsBridge : IDisposable
{
    void PublishTree(SemanticsTree tree);
    void Announce(string message);
}

/// <summary>
/// Headless test/CI semantics bridge retaining the latest published tree and announcements.
/// </summary>
public sealed class HeadlessSemanticsBridge : ISemanticsBridge
{
    private readonly List<string> _announcements = new();
    public SemanticsTree? LatestTree { get; private set; }
    public IReadOnlyList<string> Announcements => _announcements;

    public void PublishTree(SemanticsTree tree)
    {
        LatestTree = tree ?? throw new ArgumentNullException(nameof(tree));
    }

    public void Announce(string message)
    {
        if (!string.IsNullOrEmpty(message))
            _announcements.Add(message);
    }

    public void Dispose() { }
}
