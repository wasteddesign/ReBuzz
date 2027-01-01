using System;
using BuzzGUI.Interfaces;

namespace BuzzGUI.SequenceEditor
{
	public static class SongExtent
	{
		// How far a sequence editor has to reach, in ticks: to the song end marker, or to the
		// end of the last bar with something in it if that is later. The marker can be anywhere.
		// Set End moves it to the cursor when the loop end is already there, and the patterns
		// after it must still be reachable.
		public static int GetViewEnd(ISong song, TimeSignatureList timeSignatures)
		{
			int lastTick = -1;

			foreach (var sequence in song.Sequences)
			{
				foreach (var e in sequence.Events)
				{
					// Only patterns have a span
					lastTick = Math.Max(lastTick, e.Key + Math.Max(1, e.Value.Span) - 1);
				}
			}

			if (lastTick < song.SongEnd) return song.SongEnd;

			int barStart = timeSignatures.Snap(lastTick, int.MaxValue);
			return barStart + timeSignatures.GetBarLengthAt(barStart);
		}
	}
}
