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

    private readonly int[] table = new int[Color.Count * Square.Count * Square.Count];

    // The values of one color for MovePicker, index from * Square.Count + to
    public ReadOnlySpan<int> ForColor(int color) => table.AsSpan(color * SquarePairs, SquarePairs);

    public void Add(int color, Move move, int bonus)
    {
        ref int entry = ref table[color * SquarePairs + move.From * Square.Count + move.To];
        entry += bonus;
        if (entry >= Max)
        {
            Halve();
        }
    }

    public void Halve()
    {
        for (int i = 0; i < table.Length; i++)
        {
            table[i] /= 2;
        }
    }

    public void Clear()
    {
        Array.Clear(table);
    }
}
