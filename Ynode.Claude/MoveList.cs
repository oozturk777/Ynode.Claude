using System.Runtime.CompilerServices;

namespace Ynode.Claude;

// 256 moves stored inline (no heap array); used only inside MoveList
[InlineArray(MoveList.Capacity)]
internal struct MoveBuffer
{
    private Move element;
}

// Stack-only move list: create it as a local, e.g. inside Search().
// "ref struct" means it can never be moved to the heap.
// Pass it with "ref" so the ~1 KB buffer is not copied.
public ref struct MoveList
{
    // Max legal moves in any chess position is 218
    public const int Capacity = 256;

    private MoveBuffer moves;

    public int Count { get; private set; }

    public Move this[int index]
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get
        {
            return moves[index];
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Add(Move move)
    {
        moves[Count++] = move;
    }

    // Exchanges two entries (used by move ordering)
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Swap(int a, int b)
    {
        (moves[a], moves[b]) = (moves[b], moves[a]);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Clear()
    {
        Count = 0;
    }
}
