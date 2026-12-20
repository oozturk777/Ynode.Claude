using System.Runtime.CompilerServices;

namespace Ynode.Claude;

// Evaluation: material only (starting point of version 0001).
// The score is in centipawns, from the side to move's point of view
// (positive = good for the side to move), as negamax expects.
public static class Eval
{
    // Indexed by Piece (Pawn..King). The king has no material value.
    public static readonly int[] PieceValue = { 100, 320, 330, 500, 900, 0 };

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Evaluate(in Pos pos)
    {
        int us = pos.SideToMove;
        int them = us ^ 1;
        int score = 0;

        for (int piece = Piece.Pawn; piece < Piece.King; piece++)
        {
            int count = BitOps.PopCount(pos.Pieces(us, piece)) - BitOps.PopCount(pos.Pieces(them, piece));
            score += count * PieceValue[piece];
        }

        return score;
    }
}
