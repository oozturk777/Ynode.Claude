using System.Runtime.CompilerServices;

namespace Ynode.Claude;

// Quiet (butterfly) history: [color][from][to], how often a quiet move caused a beta cutoff,
// weighted by depth. MovePicker orders quiet moves by it.
// Part of History; one instance per Searcher.
public sealed class QuietHistory
{
    // All values are halved when one reaches this (old knowledge must not outweigh new)
    private const int Max = 1 << 20;

    // One value per from-to pair of one color
    private const int SquarePairs = Square.Count * Square.Count;

    private readonly int[] scores = new int[Color.Count * Square.Count * Square.Count];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int GetScore(int color, Move move)
    {
        return scores[Index(color, move)];
    }

    public void AddScore(int color, Move move, int bonus)
    {
        ref int entry = ref scores[Index(color, move)];
        entry += bonus;
        if (entry >= Max)
        {
            Halve();
        }
    }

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

    // [color][from][to]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Index(int color, Move move)
    {
        return color * SquarePairs + move.From * Square.Count + move.To;
    }
}
