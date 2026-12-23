using System.Runtime.CompilerServices;

namespace Ynode.Claude;

// Killer moves: two quiet moves per ply that caused a beta cutoff.
// Sibling nodes (same ply, other parts of the tree) try them early.
// Part of History; one instance per Searcher.
public sealed class Killers
{
    private const int PerPly = 2;   // first and second killer

    private readonly Move[] moves = new Move[Searcher.MaxPly * PerPly];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Move First(int ply) => moves[ply * PerPly];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Move Second(int ply) => moves[ply * PerPly + 1];

    // A quiet move caused a beta cutoff: it becomes the first killer of this ply,
    // the old first one moves to the second slot
    public void Add(int ply, Move move)
    {
        int k = ply * PerPly;
        if (moves[k] != move)
        {
            moves[k + 1] = moves[k];
            moves[k] = move;
        }
    }

    // Forget both killers of one ply
    public void Clear(int ply)
    {
        moves[ply * PerPly] = Move.None;
        moves[ply * PerPly + 1] = Move.None;
    }

    public void ClearAll()
    {
        Array.Clear(moves);
    }
}
