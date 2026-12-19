namespace Glacier.Mobile.UI.Controls;

using System;
using System.Collections.Generic;
using System.IO;
using Glacier.Mobile.Accessibility;
using Glacier.Mobile.UI.Text;
using SkiaSharp;

public enum TextAlignment : byte
{
    Start,
    Center,
    End
}

/// <summary>
/// Text label rendered with HarfBuzzSharp OpenType shaping, proper baseline ascent alignment,
/// multi-line word wrapping, and cross-platform Android/iOS/Desktop system font fallback.
/// </summary>
public class Label : MobileView
{
    internal static readonly SKTypeface RegularTypeface = ResolveTypeface(SKFontStyleWeight.Normal);
    internal static readonly SKTypeface SemiBoldTypeface = ResolveTypeface(SKFontStyleWeight.SemiBold);
    internal static readonly SKTypeface BoldTypeface = ResolveTypeface(SKFontStyleWeight.Bold);
    public static SKTypeface DefaultTypeface => RegularTypeface;

    private static SKTypeface ResolveTypeface(SKFontStyleWeight weight)
    {
        bool bold = weight >= SKFontStyleWeight.SemiBold;
        string[] families = ["Roboto", "SF Pro Text", "Helvetica Neue", "Arial", "DejaVu Sans", "Liberation Sans", "Noto Sans", "Segoe UI"];
        foreach (string family in families)
        {
            var tf = SKTypeface.FromFamilyName(family, weight, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright);
            if (tf != null)
            {
                if (string.Equals(tf.FamilyName, family, StringComparison.OrdinalIgnoreCase) && tf.ContainsGlyphs("Aa0"))
                    return tf;
                tf.Dispose();
            }
        }

        string[] candidatePaths = bold
            ? [
                "/system/fonts/Roboto-Bold.ttf",
                "/system/fonts/NotoSans-Bold.ttf",
                "/System/Library/Fonts/Supplemental/Arial Bold.ttf",
                "/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf",
                "/usr/share/fonts/truetype/liberation/LiberationSans-Bold.ttf",
                "/usr/share/fonts/TTF/DejaVuSans-Bold.ttf",
                "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf"
              ]
            : [
                "/system/fonts/Roboto-Regular.ttf",
                "/system/fonts/NotoSans-Regular.ttf",
                "/System/Library/Fonts/Supplemental/Arial.ttf",
                "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf",
                "/usr/share/fonts/truetype/liberation/LiberationSans-Regular.ttf",
                "/usr/share/fonts/TTF/DejaVuSans.ttf"
              ];

        foreach (string path in candidatePaths)
        {
            if (File.Exists(path))
            {
                var fileTf = SKTypeface.FromFile(path);
                if (fileTf != null)
                {
                    if (fileTf.ContainsGlyphs("Aa0")) return fileTf;
                    fileTf.Dispose();
                }
            }
        }

        return SKTypeface.Default;
    }

    private string _text;
    private float _fontSize = 16f;
    private Color4 _textColor = Color4.White;
    private bool _isBold;
    private TextAlignment _alignment = TextAlignment.Start;
    private bool _wordWrap;
    private int _maxLines = 1;
    private readonly List<ShapedLine> _wrappedLines = new(2);

    public string Text
    {
        get => _text;
        set
        {
            string next = value ?? string.Empty;
            if (!string.Equals(_text, next, StringComparison.Ordinal))
            {
                _text = next;
                InvalidateMeasure();
            }
        }
    }

    public float FontSize
    {
        get => _fontSize;
        set { if (!(_fontSize.Equals(value))) { _fontSize = value; InvalidateMeasure(); } }
    }

    public Color4 TextColor
    {
        get => _textColor;
        set { if (_textColor != value) { _textColor = value; InvalidateRender(); } }
    }

    public bool IsBold
    {
        get => _isBold;
        set { if (_isBold != value) { _isBold = value; InvalidateMeasure(); } }
    }

    public TextAlignment Alignment
    {
        get => _alignment;
        set { if (_alignment != value) { _alignment = value; InvalidateRender(); } }
    }

    public bool WordWrap
    {
        get => _wordWrap;
        set { if (_wordWrap != value) { _wordWrap = value; if (_wordWrap && _maxLines == 1) _maxLines = 0; InvalidateMeasure(); } }
    }

    public int MaxLines
    {
        get => _maxLines;
        set { if (_maxLines != value) { _maxLines = Math.Max(0, value); InvalidateMeasure(); } }
    }

    public bool UseHarfBuzzShaping { get; set; } = true;

    public Label(string text = "")
    {
        _text = text ?? string.Empty;
        AccessibilityRole = SemanticsRole.Text;
    }

    internal void SetTextDirect(ReadOnlySpan<char> chars)
    {
        if (chars.SequenceEqual(_text.AsSpan())) return;
        _text = new string(chars);
        InvalidateMeasure();
    }

    public override void Measure(float availableWidth, float availableHeight)
    {
        var typeface = _isBold ? BoldTypeface : RegularTypeface;
        float maxInnerW = MathF.Max(0f, (!float.IsNaN(Width) ? Width : availableWidth - Margin.Horizontal) - Padding.Horizontal);

        if (UseHarfBuzzShaping)
        {
            if (_wordWrap || _maxLines != 1 || _text.Contains('\n'))
            {
                TextShaper.WrapParagraph(_text, typeface, _fontSize, _wordWrap ? maxInnerW : float.PositiveInfinity, _maxLines, _wrappedLines);
                float maxW = 0f;
                float totalH = 0f;
                for (int i = 0; i < _wrappedLines.Count; i++)
                {
                    maxW = MathF.Max(maxW, _wrappedLines[i].Width);
                    totalH += _wrappedLines[i].Height;
                }
                ActualWidth = !float.IsNaN(Width) ? Width : MathF.Min(availableWidth, maxW + Margin.Horizontal + Padding.Horizontal);
                ActualHeight = !float.IsNaN(Height) ? Height : MathF.Min(availableHeight, totalH + Margin.Vertical + Padding.Vertical);
                return;
            }

            var shaped = TextShaper.ShapeSingleLine(_text, typeface, _fontSize);
            float textWidth = shaped.Width;
            if (textWidth <= 0f && !string.IsNullOrEmpty(_text))
                textWidth = _text.Length * _fontSize * 0.55f;

            float mw = !float.IsNaN(Width) ? Width : textWidth + Margin.Horizontal + Padding.Horizontal;
            float mh = !float.IsNaN(Height) ? Height : MathF.Max(_fontSize * 1.3f, shaped.Height) + Margin.Vertical + Padding.Vertical;
            ActualWidth = MathF.Min(availableWidth, mw);
            ActualHeight = MathF.Min(availableHeight, mh);
            return;
        }

        var paint = SkiaScratchCache.AcquireTextPaint(typeface, _fontSize, _textColor.ToSKColor(), isAntialias: true);
        var textBounds = new SKRect();
        paint.MeasureText(_text, ref textBounds);
        float tw = textBounds.Width;
        if (tw <= 0f && !string.IsNullOrEmpty(_text)) tw = _text.Length * _fontSize * 0.55f;
        ActualWidth = MathF.Min(availableWidth, !float.IsNaN(Width) ? Width : tw + Margin.Horizontal + Padding.Horizontal);
        ActualHeight = MathF.Min(availableHeight, !float.IsNaN(Height) ? Height : _fontSize * 1.3f + Margin.Vertical + Padding.Vertical);
    }

    public override void Render(SKCanvas canvas)
    {
        if (!IsVisible || Opacity <= 0.001f) return;
        bool pushed = BeginLayer(canvas);
        try
        {
            RenderBackground(canvas);
            if (string.IsNullOrEmpty(_text)) return;

            var typeface = _isBold ? BoldTypeface : RegularTypeface;
            var paint = SkiaScratchCache.AcquireTextPaint(typeface, _fontSize, _textColor.ToSKColor(), isAntialias: true);

            if (UseHarfBuzzShaping)
            {
                if (_wordWrap || _maxLines != 1 || _text.Contains('\n'))
                {
                    float innerW = MathF.Max(0f, ActualWidth - Padding.Horizontal);
                    TextShaper.WrapParagraph(_text, typeface, _fontSize, _wordWrap ? innerW : float.PositiveInfinity, _maxLines, _wrappedLines);
                    float curY = Y + Padding.Top;
                    for (int i = 0; i < _wrappedLines.Count; i++)
                    {
                        DrawShapedLine(canvas, paint, _wrappedLines[i], curY);
                        curY += _wrappedLines[i].Height;
                    }
                    return;
                }

                var line = TextShaper.ShapeSingleLine(_text, typeface, _fontSize);
                DrawShapedLine(canvas, paint, line, Y + Padding.Top);
                return;
            }

            float textX = X + Padding.Left;
            if (_alignment == TextAlignment.Center)
                textX = X + (ActualWidth - paint.MeasureText(_text)) * 0.5f;
            else if (_alignment == TextAlignment.End)
                textX = X + ActualWidth - Padding.Right - paint.MeasureText(_text);

            float textY = Y + Padding.Top - paint.FontMetrics.Ascent;
            canvas.DrawText(_text, textX, textY, paint);
        }
        finally
        {
            if (pushed) canvas.Restore();
        }
    }

    private void DrawShapedLine(SKCanvas canvas, SKPaint paint, ShapedLine line, float topY)
    {
        float textX = X + Padding.Left;
        if (_alignment == TextAlignment.Center)
            textX = X + (ActualWidth - line.Width) * 0.5f;
        else if (_alignment == TextAlignment.End)
            textX = X + ActualWidth - Padding.Right - line.Width;

        float baselineY = topY + line.Baseline;
        if (line.TextBlob != null)
            canvas.DrawText(line.TextBlob, textX, baselineY, paint);
        else
            canvas.DrawText(line.Text, textX, baselineY, paint);
    }

    public override void CollectSemantics(SemanticsTreeBuilder builder, int parentId, float offsetX = 0f, float offsetY = 0f)
    {
        if (!IsVisible) return;
        builder.AddNode(
            parentId,
            this is Header ? SemanticsRole.Header : AccessibilityRole,
            AccessibilityLabel ?? _text,
            string.Empty,
            AccessibilityHint ?? string.Empty,
            IsEnabled ? SemanticsFlags.Enabled : SemanticsFlags.None,
            SemanticsActions.None,
            new SemanticsBounds(X + offsetX + TranslationX, Y + offsetY + TranslationY, ActualWidth, ActualHeight));
    }
}
