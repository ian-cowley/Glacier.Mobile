namespace Glacier.Mobile.UI.Controls;

using System;
using System.Collections.Generic;
using System.Text;
using Glacier.Mobile.Accessibility;
using Glacier.Mobile.Input;
using Glacier.Mobile.UI.Text;
using SkiaSharp;

/// <summary>
/// Editable mobile text input field with HarfBuzz caret hit-testing, IME composition buffer,
/// selection range, undo/redo history, and password masking.
/// </summary>
public sealed class TextInput : MobileView
{
    private readonly StringBuilder _buffer = new();
    private readonly Stack<(string Text, int Caret)> _undoStack = new();
    private readonly TapGestureRecognizer _tapRecognizer;
    private ITextInputBridge? _imeBridge;
    private string _composingText = string.Empty;
    private float _blinkTimer;
    private bool _caretVisible = true;

    public string Text
    {
        get => _buffer.ToString();
        set
        {
            string next = value ?? string.Empty;
            if (!string.Equals(_buffer.ToString(), next, StringComparison.Ordinal))
            {
                PushUndo();
                _buffer.Clear();
                _buffer.Append(next);
                CaretIndex = Math.Clamp(CaretIndex, 0, _buffer.Length);
                SelectionStart = CaretIndex;
                SelectionEnd = CaretIndex;
                TextChanged?.Invoke(this, next);
                InvalidateRender();
            }
        }
    }

    public string HintText { get; set; } = string.Empty;
    public bool IsPassword { get; set; }
    public float FontSize { get; set; } = 15f;
    public float CornerRadius { get; set; } = 8f;
    public Color4 TextColor { get; set; } = Color4.White;
    public Color4 HintTextColor { get; set; } = new(130, 145, 165, 255);
    public Color4 BorderColor { get; set; } = new(65, 78, 98, 255);
    public Color4 FocusedBorderColor { get; set; } = Color4.GlacierBlue;

    public int CaretIndex { get; private set; }
    public int SelectionStart { get; private set; }
    public int SelectionEnd { get; private set; }
    public string ComposingText => _composingText;

    public ITextInputBridge? ImeBridge
    {
        get => _imeBridge;
        set
        {
            DetachIme();
            _imeBridge = value;
            AttachIme();
        }
    }

    public event Action<TextInput, string>? TextChanged;
    public event Action<TextInput, string>? Submitted;

    protected internal override bool HasActiveAnimations => IsFocused;

    public TextInput(string initialText = "", string hintText = "")
    {
        if (!string.IsNullOrEmpty(initialText))
        {
            _buffer.Append(initialText);
            CaretIndex = _buffer.Length;
            SelectionStart = CaretIndex;
            SelectionEnd = CaretIndex;
        }
        HintText = hintText;
        BackgroundColor = new Color4(22, 27, 36, 255);
        Padding = new Thickness(12f, 10f);
        Height = 44f;
        AccessibilityRole = SemanticsRole.TextField;

        _tapRecognizer = new TapGestureRecognizer();
        _tapRecognizer.Tapped += FocusAndShowIme;
        GestureRecognizers.Add(_tapRecognizer);
    }

    private void AttachIme()
    {
        if (_imeBridge == null) return;
        _imeBridge.TextCommitted += CommitText;
        _imeBridge.ComposingTextChanged += SetComposingText;
        _imeBridge.BackspacePressed += Backspace;
        _imeBridge.SubmitPressed += Submit;
    }

    private void DetachIme()
    {
        if (_imeBridge == null) return;
        _imeBridge.TextCommitted -= CommitText;
        _imeBridge.ComposingTextChanged -= SetComposingText;
        _imeBridge.BackspacePressed -= Backspace;
        _imeBridge.SubmitPressed -= Submit;
    }

    public void FocusAndShowIme()
    {
        if (!IsEnabled) return;
        IsFocused = true;
        _caretVisible = true;
        _blinkTimer = 0f;
        _imeBridge?.ShowKeyboard(Text, SelectionStart, SelectionEnd, IsPassword);
        SyncImeCursorRect();
    }

    public void Unfocus()
    {
        IsFocused = false;
        _composingText = string.Empty;
        _imeBridge?.HideKeyboard();
    }

    public override void ProcessTouch(in TouchEvent touch)
    {
        if (IsEnabled && touch.Phase == TouchPhase.Began)
        {
            string display = GetDisplayString();
            var shaped = TextShaper.ShapeSingleLine(display, Label.RegularTypeface, FontSize);
            float localX = touch.X - (X + Padding.Left);
            int idx = shaped.HitTestCluster(localX);
            CaretIndex = Math.Clamp(idx, 0, _buffer.Length);
            SelectionStart = CaretIndex;
            SelectionEnd = CaretIndex;
            FocusAndShowIme();
            InvalidateRender();
        }
        base.ProcessTouch(in touch);
    }

    public void CommitText(string input)
    {
        if (!IsEnabled || string.IsNullOrEmpty(input)) return;
        PushUndo();
        _composingText = string.Empty;
        DeleteSelectionInternal();
        _buffer.Insert(CaretIndex, input);
        CaretIndex += input.Length;
        SelectionStart = CaretIndex;
        SelectionEnd = CaretIndex;
        _imeBridge?.UpdateSelection(SelectionStart, SelectionEnd);
        SyncImeCursorRect();
        TextChanged?.Invoke(this, Text);
        InvalidateRender();
    }

    public void SetComposingText(string composing)
    {
        if (!IsEnabled) return;
        _composingText = composing ?? string.Empty;
        InvalidateRender();
    }

    public void Backspace()
    {
        if (!IsEnabled) return;
        if (!string.IsNullOrEmpty(_composingText))
        {
            _composingText = _composingText.Length > 1 ? _composingText[..^1] : string.Empty;
            InvalidateRender();
            return;
        }

        if (SelectionStart != SelectionEnd)
        {
            PushUndo();
            DeleteSelectionInternal();
        }
        else if (CaretIndex > 0)
        {
            PushUndo();
            _buffer.Remove(CaretIndex - 1, 1);
            CaretIndex--;
            SelectionStart = CaretIndex;
            SelectionEnd = CaretIndex;
        }
        else
        {
            return;
        }

        _imeBridge?.UpdateSelection(SelectionStart, SelectionEnd);
        SyncImeCursorRect();
        TextChanged?.Invoke(this, Text);
        InvalidateRender();
    }

    public void SetSelection(int start, int end)
    {
        int s = Math.Clamp(Math.Min(start, end), 0, _buffer.Length);
        int e = Math.Clamp(Math.Max(start, end), 0, _buffer.Length);
        SelectionStart = s;
        SelectionEnd = e;
        CaretIndex = e;
        _imeBridge?.UpdateSelection(s, e);
        SyncImeCursorRect();
        InvalidateRender();
    }

    public bool Undo()
    {
        if (_undoStack.Count == 0) return false;
        var (prevText, prevCaret) = _undoStack.Pop();
        _buffer.Clear();
        _buffer.Append(prevText);
        CaretIndex = Math.Clamp(prevCaret, 0, _buffer.Length);
        SelectionStart = CaretIndex;
        SelectionEnd = CaretIndex;
        TextChanged?.Invoke(this, Text);
        InvalidateRender();
        return true;
    }

    public void Submit()
    {
        Submitted?.Invoke(this, Text);
    }

    private void PushUndo()
    {
        if (_undoStack.Count < 32)
            _undoStack.Push((_buffer.ToString(), CaretIndex));
    }

    private void DeleteSelectionInternal()
    {
        if (SelectionStart == SelectionEnd) return;
        int start = Math.Min(SelectionStart, SelectionEnd);
        int len = Math.Abs(SelectionEnd - SelectionStart);
        _buffer.Remove(start, len);
        CaretIndex = start;
        SelectionStart = start;
        SelectionEnd = start;
    }

    private string GetDisplayString()
    {
        string raw = string.IsNullOrEmpty(_composingText)
            ? _buffer.ToString()
            : _buffer.ToString().Insert(CaretIndex, _composingText);

        if (!IsPassword || raw.Length == 0) return raw;
        return new string('\u2022', raw.Length);
    }

    private void SyncImeCursorRect()
    {
        if (_imeBridge == null) return;
        string display = GetDisplayString();
        var shaped = TextShaper.ShapeSingleLine(display, Label.RegularTypeface, FontSize);
        int idx = Math.Clamp(CaretIndex + _composingText.Length, 0, shaped.CaretOffsets.Length - 1);
        float cx = X + Padding.Left + shaped.CaretOffsets[idx];
        _imeBridge.UpdateCursorRect(cx, Y + Padding.Top, 2f, FontSize * 1.2f);
    }

    public override void Update(float dt)
    {
        if (!IsFocused || dt <= 0f) return;
        _blinkTimer += dt;
        if (_blinkTimer >= 0.53f)
        {
            _blinkTimer = 0f;
            _caretVisible = !_caretVisible;
            InvalidateRender();
        }
    }

    public override void Render(SKCanvas canvas)
    {
        if (!IsVisible || Opacity <= 0.001f) return;

        bool pushed = BeginLayer(canvas);
        try
        {
            var rr = SkiaScratchCache.AcquireRoundRect(X, Y, X + ActualWidth, Y + ActualHeight, CornerRadius);
            var bgPaint = SkiaScratchCache.AcquireFillPaint(BackgroundColor.ToSKColor(), isAntialias: true);
            canvas.DrawRoundRect(rr, bgPaint);

            var borderPaint = SkiaScratchCache.AcquireStrokePaint(
                (IsFocused ? FocusedBorderColor : BorderColor).ToSKColor(),
                IsFocused ? 1.75f : 1f,
                isAntialias: true);
            canvas.DrawRoundRect(rr, borderPaint);

            string display = GetDisplayString();
            bool showHint = string.IsNullOrEmpty(display) && !string.IsNullOrEmpty(HintText);
            string toDraw = showHint ? HintText : display;
            var textColor = showHint ? HintTextColor : TextColor;

            var shaped = TextShaper.ShapeSingleLine(toDraw, Label.RegularTypeface, FontSize);
            float textX = X + Padding.Left;
            float baselineY = Y + (ActualHeight - shaped.Height) * 0.5f + shaped.Baseline;

            canvas.Save();
            canvas.ClipRect(new SKRect(X + Padding.Left, Y + 2f, X + ActualWidth - Padding.Right, Y + ActualHeight - 2f));

            if (!showHint && SelectionStart != SelectionEnd)
            {
                int s = Math.Clamp(SelectionStart, 0, shaped.CaretOffsets.Length - 1);
                int e = Math.Clamp(SelectionEnd, 0, shaped.CaretOffsets.Length - 1);
                float sx = textX + shaped.CaretOffsets[s];
                float ex = textX + shaped.CaretOffsets[e];
                var selPaint = SkiaScratchCache.AcquireFillPaint(new SKColor(50, 180, 255, 80), isAntialias: false);
                canvas.DrawRect(sx, Y + Padding.Top, MathF.Max(1f, ex - sx), MathF.Max(FontSize * 1.2f, ActualHeight - Padding.Vertical), selPaint);
            }

            if (!string.IsNullOrEmpty(toDraw))
            {
                var textPaint = SkiaScratchCache.AcquireTextPaint(Label.RegularTypeface, FontSize, textColor.ToSKColor(), isAntialias: true);
                if (shaped.TextBlob != null)
                    canvas.DrawText(shaped.TextBlob, textX, baselineY, textPaint);
                else
                    canvas.DrawText(toDraw, textX, baselineY, textPaint);
            }

            if (IsFocused && _caretVisible)
            {
                int idx = showHint ? 0 : Math.Clamp(CaretIndex + _composingText.Length, 0, shaped.CaretOffsets.Length - 1);
                float cx = textX + shaped.CaretOffsets[idx];
                var caretPaint = SkiaScratchCache.AcquireFillPaint(FocusedBorderColor.ToSKColor(), isAntialias: false);
                canvas.DrawRect(cx, Y + Padding.Top, 2f, MathF.Max(FontSize * 1.15f, ActualHeight - Padding.Vertical), caretPaint);
            }

            canvas.Restore();
        }
        finally
        {
            if (pushed) canvas.Restore();
        }
    }

    public override void CollectSemantics(SemanticsTreeBuilder builder, int parentId, float offsetX = 0f, float offsetY = 0f)
    {
        if (!IsVisible) return;
        var flags = (IsEnabled ? SemanticsFlags.Enabled : SemanticsFlags.None) | SemanticsFlags.Focusable | SemanticsFlags.Editable;
        if (IsFocused) flags |= SemanticsFlags.Focused;
        if (IsPassword) flags |= SemanticsFlags.Password;

        builder.AddNode(
            parentId,
            SemanticsRole.TextField,
            AccessibilityLabel ?? HintText,
            IsPassword ? string.Empty : Text,
            AccessibilityHint ?? string.Empty,
            flags,
            SemanticsActions.Tap | SemanticsActions.SetText | SemanticsActions.Focus,
            new SemanticsBounds(X + offsetX + TranslationX, Y + offsetY + TranslationY, ActualWidth, ActualHeight),
            SelectionStart,
            SelectionEnd);
    }
}
