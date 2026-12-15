namespace Glacier.Mobile.Input;

using System;
using System.Collections.Generic;

/// <summary>
/// Per-pointer gesture disambiguation arena. Once a winning recognizer claims a pointer
/// (e.g., Pan exceeding TouchSlop, LongPress firing, or Pinch engaging), competing recognizers
/// on that pointer are explicitly cancelled to prevent dual-triggering (such as tap-on-scroll).
/// </summary>
public sealed class GestureArena
{
    private sealed class PointerEntry
    {
        public readonly List<IGestureRecognizer> Competitors = new(8);
        public IGestureRecognizer? Winner;
    }

    private readonly Dictionary<int, PointerEntry> _entries = new();

    public void AddCompetitor(int pointerId, IGestureRecognizer recognizer)
    {
        ArgumentNullException.ThrowIfNull(recognizer);
        if (!_entries.TryGetValue(pointerId, out var entry))
        {
            entry = new PointerEntry();
            _entries[pointerId] = entry;
        }
        if (!entry.Competitors.Contains(recognizer))
        {
            entry.Competitors.Add(recognizer);
        }
    }

    public bool TryClaim(int pointerId, IGestureRecognizer winner)
    {
        ArgumentNullException.ThrowIfNull(winner);
        if (!_entries.TryGetValue(pointerId, out var entry))
        {
            entry = new PointerEntry { Winner = winner };
            _entries[pointerId] = entry;
            return true;
        }

        if (entry.Winner != null && !ReferenceEquals(entry.Winner, winner))
        {
            return false;
        }

        entry.Winner = winner;
        for (int i = 0; i < entry.Competitors.Count; i++)
        {
            var competitor = entry.Competitors[i];
            if (!ReferenceEquals(competitor, winner))
            {
                competitor.Reset();
            }
        }
        return true;
    }

    public IGestureRecognizer? GetWinner(int pointerId)
        => _entries.TryGetValue(pointerId, out var entry) ? entry.Winner : null;

    public void Release(int pointerId)
    {
        if (_entries.TryGetValue(pointerId, out var entry))
        {
            entry.Competitors.Clear();
            entry.Winner = null;
            _entries.Remove(pointerId);
        }
    }

    public void Clear()
    {
        _entries.Clear();
    }
}
