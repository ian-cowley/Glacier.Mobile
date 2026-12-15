#if ANDROID
namespace Glacier.Mobile.Platforms.Android;

using System;
using System.Collections.Generic;
using global::Android.Content;
using global::Android.Graphics;
using global::Android.OS;
using global::Android.Views;
using global::Android.Views.Accessibility;
using global::Android.Views.InputMethods;
using Glacier.Mobile.Accessibility;
using Glacier.Mobile.Input;

/// <summary>
/// Android IME bridge interfacing with Android <see cref="InputMethodManager"/> for software keyboard visibility.
/// </summary>
public sealed class AndroidImeBridge : ITextInputBridge
{
    private readonly View _hostView;
    public bool IsImeVisible { get; private set; }

    public event Action<string>? TextCommitted;
    public event Action<string>? ComposingTextChanged;
    public event Action? BackspacePressed;
    public event Action? SubmitPressed;

    public AndroidImeBridge(View hostView)
    {
        _hostView = hostView ?? throw new ArgumentNullException(nameof(hostView));
    }

    public void ShowKeyboard(string currentText, int selectionStart, int selectionEnd, bool isPassword = false)
    {
        if (_hostView.Context?.GetSystemService(Context.InputMethodService) is InputMethodManager imm)
        {
            _hostView.RequestFocus();
            imm.ShowSoftInput(_hostView, ShowFlags.Implicit);
            IsImeVisible = true;
        }
    }

    public void HideKeyboard()
    {
        if (_hostView.Context?.GetSystemService(Context.InputMethodService) is InputMethodManager imm)
        {
            imm.HideSoftInputFromWindow(_hostView.WindowToken, HideSoftInputFlags.None);
            IsImeVisible = false;
        }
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
/// Android TalkBack virtual accessibility node provider projecting <see cref="SemanticsTree"/>
/// nodes into <see cref="AccessibilityNodeProvider"/>.
/// </summary>
public sealed class AndroidAccessibilityBridge : AccessibilityNodeProvider, ISemanticsBridge
{
    private readonly View _hostView;
    private SemanticsTree _tree = new(Array.Empty<SemanticsNode>());

    public AndroidAccessibilityBridge(View hostView)
    {
        _hostView = hostView ?? throw new ArgumentNullException(nameof(hostView));
    }

    public void PublishTree(SemanticsTree tree)
    {
        _tree = tree ?? throw new ArgumentNullException(nameof(tree));
    }

    public void Announce(string message)
    {
        if (!string.IsNullOrEmpty(message))
            _hostView.AnnounceForAccessibility(message);
    }

    public override AccessibilityNodeInfo? CreateAccessibilityNodeInfo(int virtualViewId)
    {
        if (virtualViewId == View.NoId)
        {
            var root = AccessibilityNodeInfo.Obtain(_hostView);
            if (root == null) return null;
            _hostView.OnInitializeAccessibilityNodeInfo(root);
            foreach (var n in _tree.Nodes)
            {
                if (n.ParentId == 0) root.AddChild(_hostView, n.Id);
            }
            return root;
        }

        SemanticsNode? target = null;
        foreach (var n in _tree.Nodes)
        {
            if (n.Id == virtualViewId) { target = n; break; }
        }
        if (target == null) return null;

        var info = AccessibilityNodeInfo.Obtain(_hostView, virtualViewId);
        if (info == null) return null;

        info.PackageName = _hostView.Context?.PackageName;
        info.Text = string.IsNullOrEmpty(target.Value) ? target.Label : $"{target.Label}: {target.Value}";
        info.ContentDescription = target.Label;
        info.Enabled = (target.Flags & SemanticsFlags.Enabled) != 0;
        info.Focusable = (target.Flags & SemanticsFlags.Focusable) != 0;
        info.Focused = (target.Flags & SemanticsFlags.Focused) != 0;
        info.Checkable = target.Role is SemanticsRole.Switch or SemanticsRole.CheckBox;
        info.Checked = (target.Flags & SemanticsFlags.Checked) != 0;
        info.Editable = (target.Flags & SemanticsFlags.Editable) != 0;
        info.Scrollable = (target.Flags & SemanticsFlags.Scrollable) != 0;
        info.SetBoundsInParent(new Rect(
            (int)target.Bounds.X,
            (int)target.Bounds.Y,
            (int)(target.Bounds.X + target.Bounds.Width),
            (int)(target.Bounds.Y + target.Bounds.Height)));

        if ((target.Actions & SemanticsActions.Tap) != 0)
            info.AddAction(AccessibilityNodeInfo.ActionClick);

        return info;
    }

    public new void Dispose()
    {
        base.Dispose();
    }
}
#endif
