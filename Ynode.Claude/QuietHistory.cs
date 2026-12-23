using System.Runtime.CompilerServices;

namespace Ynode.Claude;

// Quiet (butterfly) history: [color][from][to]. A quiet move that caused a beta cutoff gets a bonus;
// the quiet moves searched before it in the same node (they did not cut) get a penalty.
// MovePicker orders quiet moves by it.
// Part of History; one instance per Searcher.
public sealed class QuietHistory
{
    // Scores stay within [-Max, Max]: every update is scaled down as the score gets near the limit
    // ("gravity"), so a score that is already high grows slowly and old knowledge fades.
    public const int Max = 1 << 14;

    // One value per from-to pair of one color
    private const int SquarePairs = Square.Count * Square.Count;

    private readonly int[] scores = new int[Color.Count * Square.Count * Square.Count];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int GetScore(int color, Move move)
    {
        return scores[Index(color, move)];
    }

    // The move caused a beta cutoff
    public void AddBonus(int color, Move move, int amount)
    {
        Update(ref scores[Index(color, move)], amount);
    }

    // The move was searched before the cutoff move and did not cut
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

    // Gravity: score += change - score * |change| / Max. At score = Max a bonus adds nothing,
    // at score = -Max a penalty takes nothing away: the score never leaves [-Max, Max]
    // (|change| <= Max).
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Update(ref int score, int change)
    {
        score += change - score * Math.Abs(change) / Max;
    }

    // [color][from][to]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Index(int color, Move move)
    {
        return color * SquarePairs + move.From * Square.Count + move.To;
    }
}
