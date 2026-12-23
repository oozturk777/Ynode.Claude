using System.Text;

namespace Ynode.Claude;

// A principal variation: the best line found by the search, first move first.
// Every Search call gets a PvPath to fill with its best line:
// best line = best move + the best line of the child that move leads to.
// A plain struct with its moves stored inline, so it lives on the stack; pass it by ref / in.
public struct PvPath
{
    // One move per ply; must equal Searcher.MaxPly (checked at compile time in InlineArrays.cs)
    public const int Capacity = 128;

    private InlineArray128<Move> moves;
    private int length;

    public readonly int Length => length;

    public readonly Move this[int index] => moves[index];

    public void Clear()
    {
        length = 0;
    }

    public void Append(Move move)
    {
        moves[length++] = move;
    }

    // Appends all moves of 'other' to the end of this line
    public void Append(in PvPath other)
    {
        for (int i = 0; i < other.length; i++)
        {
            moves[length++] = other.moves[i];
        }
    }

    // "e2e4 e7e5 g1f3"
    public readonly string ToUci()
    {
        var text = new StringBuilder();
        for (int i = 0; i < length; i++)
        {
            if (i > 0)
            {
                text.Append(' ');
            }

            text.Append(moves[i].ToUci());
        }
        return text.ToString();
    }
}
