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
        // Speaker attribution and grammar correction keep the same passage order.
        for (var i = 0; i < segments.Length; i++)
            if (this[i] != segments[i])
                this[i] = segments[i];
    }
}
