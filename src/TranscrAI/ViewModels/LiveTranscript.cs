using System.Collections.ObjectModel;
using TranscrAI.Services;

namespace TranscrAI.ViewModels;

public sealed class LiveTranscript : ObservableCollection<TranscriptSegment>
{
    // Audio tracks are decoded independently. Insert late arrivals without
    // rebuilding the passages the user is reading, including equal timestamps.
    internal void AddRange(IEnumerable<TranscriptSegment> additions)
    {
        foreach (var segment in additions)
        {
            var index = Count;
            while (index > 0 && this[index - 1].Offset > segment.Offset)
                index--;
            Insert(index, segment);
        }
    }

    internal void ApplyFinal(TranscriptSegment[] segments)
    {
        // Review can split a mixed passage, recover a reply or remove a confirmed echo.
        // Preserve unchanged rows and avoid resetting the list while someone is reading.
        for (var i = 0; i < segments.Length; i++)
        {
            while (i < Count && this[i].Offset < segments[i].Offset)
                RemoveAt(i);
            if (i == Count || segments[i].Offset < this[i].Offset)
                Insert(i, segments[i]);
            else if (this[i] != segments[i])
                this[i] = segments[i];
        }
        while (Count > segments.Length)
            RemoveAt(Count - 1);
    }
}
