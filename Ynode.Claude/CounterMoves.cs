using System.Runtime.CompilerServices;

namespace Ynode.Claude;

// Counter moves: the quiet move that last refuted the opponent's previous move,
// stored by that previous move's [piece with color][to square].
// MovePicker tries it right after the killers.
// Part of History; one instance per Searcher.
public sealed class CounterMoves
{
    private readonly Move[] moves = new Move[Piece.ColoredCount * Square.Count];

    // 'previousColor': the side that played 'previousMove' (the opponent); Move.None if there is none
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Move GetMove(int previousColor, Move previousMove)
    {
        if (previousMove == Move.None)
        {
            return Move.None;
        }

        return moves[Index(previousColor, previousMove)];
    }

    public void SetMove(int previousColor, Move previousMove, Move move)
    {
        if (previousMove == Move.None)
        {
            return;
        }

        moves[Index(previousColor, previousMove)] = move;
    }

    public void Clear()
    {
        Array.Clear(moves);
    }

    // [previous piece][previous to]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Index(int previousColor, Move previousMove)
    {
        return Piece.WithColor(previousColor, previousMove.MovingPiece) * Square.Count + previousMove.To;
    }
}
