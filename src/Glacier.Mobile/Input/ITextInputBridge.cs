namespace Glacier.Mobile.Input;

using System;

/// <summary>
/// Platform software keyboard / IME bridge contract connecting <c>TextInput</c>
/// to Android <c>GameTextInput</c>/<c>InputConnection</c> and iOS <c>UITextInput</c>.
/// </summary>
public interface ITextInputBridge : IDisposable
{
    bool IsImeVisible { get; }
    void ShowKeyboard(string currentText, int selectionStart, int selectionEnd, bool isPassword = false);
    void HideKeyboard();
    void UpdateSelection(int selectionStart, int selectionEnd);
    void UpdateCursorRect(float x, float y, float width, float height);

    event Action<string>? TextCommitted;
    event Action<string>? ComposingTextChanged;
    event Action? BackspacePressed;
    event Action? SubmitPressed;
}

/// <summary>
/// Headless IME bridge for portable CI tests and programmatic input simulation.
/// </summary>
public sealed class HeadlessTextInputBridge : ITextInputBridge
{
    public bool IsImeVisible { get; private set; }
    public string LastText { get; private set; } = string.Empty;
    public int SelectionStart { get; private set; }
    public int SelectionEnd { get; private set; }
    public (float X, float Y, float W, float H) CursorRect { get; private set; }

    public event Action<string>? TextCommitted;
    public event Action<string>? ComposingTextChanged;
    public event Action? BackspacePressed;
    public event Action? SubmitPressed;

    public void ShowKeyboard(string currentText, int selectionStart, int selectionEnd, bool isPassword = false)
    {
        IsImeVisible = true;
        LastText = currentText ?? string.Empty;
        SelectionStart = selectionStart;
        SelectionEnd = selectionEnd;
    }

    public void HideKeyboard() => IsImeVisible = false;

    public void UpdateSelection(int selectionStart, int selectionEnd)
    {
        SelectionStart = selectionStart;
        SelectionEnd = selectionEnd;
    }

    public void UpdateCursorRect(float x, float y, float width, float height)
        => CursorRect = (x, y, width, height);

    public void SimulateCommit(string text) => TextCommitted?.Invoke(text);
    public void SimulateComposing(string text) => ComposingTextChanged?.Invoke(text);
    public void SimulateBackspace() => BackspacePressed?.Invoke();
    public void SimulateSubmit() => SubmitPressed?.Invoke();

    public void Dispose() => IsImeVisible = false;
}
