using System.Runtime.CompilerServices;

namespace Ynode.Claude;

// Counter moves: the quiet move that last refuted the opponent's previous move,
// stored by that previous move's [colored piece][to square].
// MovePicker tries it right after the killers.
// Part of History; one instance per Searcher.
public sealed class CounterMoves
{
    private readonly Move[] moves = new Move[Piece.ColoredCount * Square.Count];

    // 'previousPiece': the opponent's moving piece with its color (Piece.WithColor)
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Move GetMove(int previousPiece, int previousTo)
    {
        return moves[previousPiece * Square.Count + previousTo];
    }

    public void SetMove(int previousPiece, int previousTo, Move move)
    {
        moves[previousPiece * Square.Count + previousTo] = move;
    }

    public void Clear()
    {
        Array.Clear(moves);
    }
}
