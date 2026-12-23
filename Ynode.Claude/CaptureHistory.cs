using System.Runtime.CompilerServices;

namespace Ynode.Claude;

// Capture history: [moving piece with color][to][captured piece]. A capture that caused a beta cutoff
// gets a bonus; the captures searched before the cutoff move in the same node (they did not cut) get a penalty.
// MovePicker orders captures of the same victim by it (instead of the attacker's value).
// Part of History; one instance per Searcher.
public sealed class CaptureHistory
{
    // Scores stay within [-Max, Max] ("gravity", as in QuietHistory)
    public const int Max = QuietHistory.Max;

    private readonly int[] scores = new int[Piece.ColoredCount * Square.Count * Piece.Count];

    // 'move' must be a capture
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int GetScore(int color, Move move)
    {
        return scores[Index(color, move)];
    }

    // The capture caused a beta cutoff
    public void AddBonus(int color, Move move, int amount)
    {
        Update(ref scores[Index(color, move)], amount);
    }

    // The capture was searched before the cutoff move and did not cut
    public void AddPenalty(int color, Move move, int amount)
    {
        Update(ref scores[Index(color, move)], -amount);
    }

    // New search: old knowledge weighs less
    public void Halve()
    {
        for (int i = 0; i < scores.Length; i++)
        {
            scores[i] /= 2;
        }
    }

    public void Clear()
    {
        Array.Clear(scores);
    }

    // Gravity: score += change - score * |change| / Max (the score never leaves [-Max, Max])
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Update(ref int score, int change)
    {
        score += change - score * Math.Abs(change) / Max;
    }

    // [moving piece with color][to][captured piece]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Index(int color, Move move)
    {
        return (Piece.WithColor(color, move.MovingPiece) * Square.Count + move.To) * Piece.Count + move.CapturedPiece;
    }
}
