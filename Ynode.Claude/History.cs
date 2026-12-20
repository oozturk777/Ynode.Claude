namespace Ynode.Claude;

// Move ordering knowledge learned during the search: killer moves and the quiet history.
// One instance per Searcher (with more threads, each thread has its own).
// A class, not a struct: it holds arrays and lives as a field of the Searcher; it must never be copied.
public sealed class History
{
    // All history values are halved when one reaches this (old knowledge must not outweigh new)
    private const int QuietMax = 1 << 20;

    // Killers: two quiet moves per ply that caused a beta cutoff (tried early in sibling nodes)
    private readonly Move[] killers = new Move[Searcher.MaxPly * 2];

    // Quiet history: [color][from][to], grows by depth * depth when a quiet move causes a beta cutoff
    private readonly int[] quiet = new int[2 * 64 * 64];

    // New game (ucinewgame, each bench position): forget everything
    public void Clear()
    {
        Array.Clear(killers);
        Array.Clear(quiet);
    }

    // New search (go): killers belong to the old root's plies; history is kept but weighs less
    public void NewSearch()
    {
        Array.Clear(killers);
        HalveQuiet();
    }

    public Move Killer1(int ply) => killers[ply * 2];
    public Move Killer2(int ply) => killers[ply * 2 + 1];

    // The side to move's history for MovePicker, index from * 64 + to
    public ReadOnlySpan<int> Quiet(int color) => quiet.AsSpan(color * 64 * 64, 64 * 64);

    // A quiet move caused a beta cutoff: it becomes the first killer of this ply,
    // and its history grows (deeper cutoffs count more)
    public void UpdateQuietCutoff(Move move, int color, int depth, int ply)
    {
        int k = ply * 2;
        if (killers[k] != move)
        {
            killers[k + 1] = killers[k];
            killers[k] = move;
        }

        ref int entry = ref quiet[color * 64 * 64 + move.From * 64 + move.To];
        entry += depth * depth;
        if (entry >= QuietMax)
        {
            HalveQuiet();
        }
    }

    private void HalveQuiet()
    {
        for (int i = 0; i < quiet.Length; i++)
        {
            quiet[i] /= 2;
        }
    }
}
