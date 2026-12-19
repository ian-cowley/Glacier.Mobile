namespace Glacier.Mobile.UI.Text;

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using HarfBuzzSharp;
using SkiaSharp;

/// <summary>
/// Shaped single-line output produced by <see cref="TextShaper"/> using <c>HarfBuzzSharp</c>,
/// retaining cluster X offsets for sub-glyph caret hit-testing in <c>TextInput</c>.
/// </summary>
public sealed class ShapedLine : IDisposable
{
    public string Text { get; }
    public float Width { get; }
    public float Height { get; }
    public float Baseline { get; }
    public float[] CaretOffsets { get; }
    internal SKTextBlob? TextBlob { get; }

    internal ShapedLine(string text, float width, float height, float baseline, float[] caretOffsets, SKTextBlob? blob)
    {
        Text = text;
        Width = width;
        Height = height;
        Baseline = baseline;
        CaretOffsets = caretOffsets;
        TextBlob = blob;
    }

    public int HitTestCluster(float localX)
    {
        if (CaretOffsets.Length <= 1 || localX <= 0f) return 0;
        for (int i = 0; i < CaretOffsets.Length - 1; i++)
        {
            float mid = (CaretOffsets[i] + CaretOffsets[i + 1]) * 0.5f;
            if (localX < mid) return i;
        }
        return CaretOffsets.Length - 1;
    }

    public void Dispose()
    {
        TextBlob?.Dispose();
    }
}

/// <summary>
/// OpenType text shaping engine backed by <c>HarfBuzzSharp</c> with cached <see cref="HarfBuzzSharp.Font"/> handles
/// per <see cref="SKTypeface"/> and bounded FIFO caching of shaped <see cref="SKTextBlob"/> runs.
/// </summary>
public static class TextShaper
{
    private readonly record struct ShapeCacheKey(IntPtr TypefaceHandle, float FontSize, string Text);

    private sealed class HbFontEntry : IDisposable
    {
        public readonly SKTypeface Typeface;
        public readonly byte[] FontBytes;
        public readonly ReleaseDelegate ReleaseCallback;
        public readonly Blob Blob;
        public readonly Face Face;
        public readonly Font Font;
        public readonly int UnitsPerEm;

        public HbFontEntry(SKTypeface typeface, byte[] fontBytes, ReleaseDelegate releaseCallback, Blob blob, Face face, Font font, int upem)
        {
            Typeface = typeface;
            FontBytes = fontBytes;
            ReleaseCallback = releaseCallback;
            Blob = blob;
            Face = face;
            Font = font;
            UnitsPerEm = upem;
        }

        public void Dispose()
        {
            Font.Dispose();
            Face.Dispose();
            Blob.Dispose();
        }
    }

    private static readonly object s_lock = new();
    private static readonly Dictionary<IntPtr, HbFontEntry?> s_fontCache = new();
    private static readonly Dictionary<ShapeCacheKey, ShapedLine> s_lineCache = new();
    private static readonly Queue<ShapeCacheKey> s_lruOrder = new();
    private const int MaxCacheEntries = 512;

    public static ShapedLine ShapeSingleLine(string text, SKTypeface typeface, float fontSize)
    {
        text ??= string.Empty;
        var key = new ShapeCacheKey(typeface.Handle, fontSize, text);

        lock (s_lock)
        {
            if (s_lineCache.TryGetValue(key, out var cached))
                return cached;

            var shaped = ShapeUncached(text, typeface, fontSize);
            if (s_lineCache.Count >= MaxCacheEntries && s_lruOrder.Count > 0)
            {
                // Remove from cache without disposing: live controls may still draw the returned SKTextBlob.
                var evict = s_lruOrder.Dequeue();
                s_lineCache.Remove(evict);
            }
            s_lineCache[key] = shaped;
            s_lruOrder.Enqueue(key);
            return shaped;
        }
    }

    private static ShapedLine ShapeUncached(string text, SKTypeface typeface, float fontSize)
    {
        using var paint = new SKPaint
        {
            Typeface = typeface,
            TextSize = fontSize,
            IsAntialias = true
        };
        var fm = paint.FontMetrics;
        float ascent = -fm.Ascent;
        float lineHeight = MathF.Max(fontSize * 1.25f, (-fm.Ascent) + fm.Descent + fm.Leading);

        if (string.IsNullOrEmpty(text))
        {
            return new ShapedLine(string.Empty, 0f, lineHeight, ascent, [0f], null);
        }

        var hbEntry = GetOrCreateHbFont(typeface);
        if (hbEntry == null)
        {
            // Fallback to Skia measurement if typeface stream is unavailable
            float w = paint.MeasureText(text);
            float[] offsets = new float[text.Length + 1];
            for (int i = 0; i <= text.Length; i++)
                offsets[i] = i == 0 ? 0f : paint.MeasureText(text.AsSpan(0, i));
            return new ShapedLine(text, w, lineHeight, ascent, offsets, null);
        }

        using var buffer = new HarfBuzzSharp.Buffer();
        buffer.AddUtf16(text);
        buffer.GuessSegmentProperties();
        hbEntry.Font.Shape(buffer);

        var infos = buffer.GlyphInfos;
        var positions = buffer.GlyphPositions;
        int glyphCount = infos.Length;

        if (glyphCount == 0)
        {
            return new ShapedLine(text, 0f, lineHeight, ascent, new float[text.Length + 1], null);
        }

        float scale = fontSize / Math.Max(1, hbEntry.UnitsPerEm);
        ushort[] glyphIds = new ushort[glyphCount];
        SKPoint[] glyphPts = new SKPoint[glyphCount];
        float[] caretOffsets = new float[text.Length + 1];
        bool[] clusterFilled = new bool[text.Length + 1];
        clusterFilled[0] = true;

        float cursorX = 0f;
        float cursorY = 0f;

        for (int i = 0; i < glyphCount; i++)
        {
            glyphIds[i] = (ushort)infos[i].Codepoint;
            float gx = cursorX + positions[i].XOffset * scale;
            float gy = cursorY - positions[i].YOffset * scale;
            glyphPts[i] = new SKPoint(gx, gy);

            int cluster = (int)infos[i].Cluster;
            if ((uint)cluster < (uint)caretOffsets.Length && !clusterFilled[cluster])
            {
                caretOffsets[cluster] = cursorX;
                clusterFilled[cluster] = true;
            }

            cursorX += positions[i].XAdvance * scale;
            cursorY -= positions[i].YAdvance * scale;
        }

        caretOffsets[text.Length] = cursorX;
        float lastKnown = 0f;
        for (int i = 0; i < caretOffsets.Length; i++)
        {
            if (clusterFilled[i]) lastKnown = caretOffsets[i];
            else caretOffsets[i] = lastKnown;
        }

        using var skFont = new SKFont(typeface, fontSize);
        using var blobBuilder = new SKTextBlobBuilder();
        blobBuilder.AddPositionedRun(glyphIds, skFont, glyphPts);
        var skBlob = blobBuilder.Build();

        return new ShapedLine(text, cursorX, lineHeight, ascent, caretOffsets, skBlob);
    }

    /// <summary>
    /// Wraps a paragraph into shaped lines respecting <paramref name="maxWidth"/> and optional <paramref name="maxLines"/>.
    /// </summary>
    public static void WrapParagraph(
        string text,
        SKTypeface typeface,
        float fontSize,
        float maxWidth,
        int maxLines,
        List<ShapedLine> linesOut)
    {
        linesOut.Clear();
        if (string.IsNullOrEmpty(text))
        {
            linesOut.Add(ShapeSingleLine(string.Empty, typeface, fontSize));
            return;
        }

        if (maxWidth <= 0f || float.IsInfinity(maxWidth))
        {
            linesOut.Add(ShapeSingleLine(text, typeface, fontSize));
            return;
        }

        int lineLimit = maxLines > 0 ? maxLines : int.MaxValue;
        int start = 0;
        while (start < text.Length && linesOut.Count < lineLimit)
        {
            int newline = text.IndexOf('\n', start);
            int segmentEnd = newline >= 0 ? newline : text.Length;
            string segment = text[start..segmentEnd];

            var full = ShapeSingleLine(segment, typeface, fontSize);
            if (full.Width <= maxWidth || segment.Length <= 1)
            {
                linesOut.Add(full);
            }
            else
            {
                WrapSegmentGreedy(segment, full, typeface, fontSize, maxWidth, lineLimit, linesOut);
            }

            if (newline < 0) break;
            start = newline + 1;
        }
    }

    private static void WrapSegmentGreedy(
        string segment,
        ShapedLine fullLine,
        SKTypeface typeface,
        float fontSize,
        float maxWidth,
        int lineLimit,
        List<ShapedLine> linesOut)
    {
        float[] offsets = fullLine.CaretOffsets;
        int pos = 0;
        while (pos < segment.Length && linesOut.Count < lineLimit)
        {
            int bestEnd = pos + 1;
            int lastSpace = -1;
            float baseX = pos < offsets.Length ? offsets[pos] : 0f;

            for (int end = pos + 1; end <= segment.Length; end++)
            {
                if (segment[end - 1] == ' ') lastSpace = end - 1;
                float approxWidth = end < offsets.Length ? offsets[end] - baseX : fullLine.Width - baseX;
                if (approxWidth <= maxWidth)
                {
                    bestEnd = end;
                }
                else
                {
                    if (lastSpace > pos) bestEnd = lastSpace;
                    break;
                }
            }

            string piece = segment[pos..bestEnd].TrimEnd();
            linesOut.Add(ShapeSingleLine(piece, typeface, fontSize));
            pos = bestEnd;
            while (pos < segment.Length && segment[pos] == ' ') pos++;
        }
    }

    private static HbFontEntry? GetOrCreateHbFont(SKTypeface typeface)
    {
        if (s_fontCache.TryGetValue(typeface.Handle, out var entry))
            return entry;

        using var stream = typeface.OpenStream(out int ttcIndex);
        if (stream == null || stream.Length <= 0)
        {
            s_fontCache[typeface.Handle] = null;
            return null;
        }

        byte[] fontBytes = new byte[stream.Length];
        int bytesRead = stream.Read(fontBytes, fontBytes.Length);
        if (bytesRead <= 0)
        {
            s_fontCache[typeface.Handle] = null;
            return null;
        }

        var pinned = GCHandle.Alloc(fontBytes, GCHandleType.Pinned);
        ReleaseDelegate releaseCallback = () =>
        {
            if (pinned.IsAllocated) pinned.Free();
        };
        Blob blob;
        try
        {
            blob = new Blob(pinned.AddrOfPinnedObject(), bytesRead, MemoryMode.ReadOnly, releaseCallback);
        }
        catch
        {
            if (pinned.IsAllocated) pinned.Free();
            throw;
        }
        var face = new Face(blob, (uint)Math.Max(0, ttcIndex));
        int upem = face.UnitsPerEm > 0 ? face.UnitsPerEm : (typeface.UnitsPerEm > 0 ? typeface.UnitsPerEm : 1000);
        var font = new Font(face);
        font.SetScale(upem, upem);

        entry = new HbFontEntry(typeface, fontBytes, releaseCallback, blob, face, font, upem);
        s_fontCache[typeface.Handle] = entry;
        return entry;
    }

    public static void ClearCache()
    {
        lock (s_lock)
        {
            // Do not force-dispose cached ShapedLine instances that live UI controls may still reference.
            s_lineCache.Clear();
            s_lruOrder.Clear();
        }
    }
}
