#if IOS || MACCATALYST
namespace Glacier.Mobile.Platforms.iOS;

using System;
using System.Collections.Generic;
using CoreGraphics;
using Foundation;
using Glacier.Mobile.Accessibility;
using Glacier.Mobile.Input;
using UIKit;

/// <summary>
/// Apple UIKit text-input bridge hosting a hidden <c>UIKeyInput</c> responder for native iOS IME &amp; autocorrect.
/// </summary>
public sealed class IosTextInputBridge : ITextInputBridge
{
    private readonly UIView _hostView;
    public bool IsImeVisible { get; private set; }

    public event Action<string>? TextCommitted;
    public event Action<string>? ComposingTextChanged;
    public event Action? BackspacePressed;
    public event Action? SubmitPressed;

    public IosTextInputBridge(UIView hostView)
    {
        _hostView = hostView ?? throw new ArgumentNullException(nameof(hostView));
    }

    public void ShowKeyboard(string currentText, int selectionStart, int selectionEnd, bool isPassword = false)
    {
        _hostView.BecomeFirstResponder();
        IsImeVisible = true;
    }

    public void HideKeyboard()
    {
        _hostView.ResignFirstResponder();
        IsImeVisible = false;
    }

    public void UpdateSelection(int selectionStart, int selectionEnd) { }
    public void UpdateCursorRect(float x, float y, float width, float height) { }

    public void DispatchCommitText(string text) => TextCommitted?.Invoke(text);
    public void DispatchComposingText(string text) => ComposingTextChanged?.Invoke(text);
    public void DispatchBackspace() => BackspacePressed?.Invoke();
    public void DispatchSubmit() => SubmitPressed?.Invoke();

    public void Dispose() => HideKeyboard();
}

/// <summary>
/// Apple VoiceOver accessibility bridge projecting <see cref="SemanticsTree"/> into <see cref="UIAccessibilityElement"/> items.
/// </summary>
public sealed class IosAccessibilityBridge : ISemanticsBridge
{
    private readonly UIView _container;
    private readonly List<UIAccessibilityElement> _elements = new();

    public IosAccessibilityBridge(UIView container)
    {
        _container = container ?? throw new ArgumentNullException(nameof(container));
        _container.IsAccessibilityElement = false;
    }

    public void PublishTree(SemanticsTree tree)
    {
        ArgumentNullException.ThrowIfNull(tree);
        foreach (var el in _elements) el.Dispose();
        _elements.Clear();

        foreach (var node in tree.Nodes)
        {
            if (node.Role == SemanticsRole.None) continue;
            var el = new UIAccessibilityElement(_container)
            {
                AccessibilityLabel = node.Label,
                AccessibilityValue = node.Value,
                AccessibilityHint = node.Hint,
                AccessibilityFrameInContainerSpace = new CGRect(node.Bounds.X, node.Bounds.Y, node.Bounds.Width, node.Bounds.Height),
                IsAccessibilityElement = true,
                AccessibilityTraits = MapTraits(node)
            };
            _elements.Add(el);
        }

        _container.SetAccessibilityElements(_elements.ToArray());
    }

    private static UIAccessibilityTrait MapTraits(SemanticsNode node)
    {
        UIAccessibilityTrait traits = node.Role switch
        {
            SemanticsRole.Button => UIAccessibilityTrait.Button,
            SemanticsRole.Header => UIAccessibilityTrait.Header,
            SemanticsRole.Image => UIAccessibilityTrait.Image,
            SemanticsRole.Slider => UIAccessibilityTrait.Adjustable,
            _ => UIAccessibilityTrait.None
        };
        if ((node.Flags & SemanticsFlags.Selected) != 0) traits |= UIAccessibilityTrait.Selected;
        if ((node.Flags & SemanticsFlags.Enabled) == 0) traits |= UIAccessibilityTrait.NotEnabled;
        return traits;
    }

    public void Announce(string message)
    {
        if (!string.IsNullOrEmpty(message))
            UIAccessibility.PostNotification(UIAccessibilityPostNotification.Announcement, new NSString(message));
    }

    public void Dispose()
    {
        foreach (var el in _elements) el.Dispose();
        _elements.Clear();
    }
}
#endif
