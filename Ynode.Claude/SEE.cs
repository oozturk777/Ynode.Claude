namespace Ynode.Claude;

// Static exchange evaluation: the material result of a move when both sides keep capturing
// on its target square, each with its least valuable piece, and each may stop when going on
// would lose. No search: only the pieces that attack the square, x-rays included.
//
//   SEE > 0  the move wins material      SEE = 0  even trade (or a safe quiet move)
//   SEE < 0  the move loses material (e.g. a queen takes a defended pawn, a piece moves to a guarded square)
//
// Simplifications (as usual for SEE): pins and checks are ignored, and a pawn that recaptures
// on the last rank is not promoted. The move itself may be a promotion or en passant.
public static class SEE
{
    // The king can never be won: losing it is worth more than all the other material
    private const int KingValue = 20000;

    // The evaluation's material values (one source), with the king's value set above
    private static readonly int[] value = BuildValues();

    private static int[] BuildValues()
    {
        int[] values = (int[])Eval.PieceValue.Clone();
        values[Piece.King] = KingValue;
        return values;
    }

    public static int PieceValue(int piece)
    {
        return value[piece];
    }

    // A capture of a piece worth at least the capturer: its SEE is >= 0 without computing it
    // (the worst case is losing the capturer for the captured piece)
    public static bool TakesEqualOrMore(Move move)
    {
        return move.IsCapture && !move.IsPromotion && value[move.CapturedPiece] >= value[move.MovingPiece];
    }

    // 'move' must be a pseudo-legal move of the side to move in 'pos'
    public static int Evaluate(in Pos pos, Move move)
    {
        int from = move.From;
        int to = move.To;
        int us = pos.SideToMove;
        BitBoard occupied = pos.Occupied() ^ BitOps.SquareBB(from);

        // gain[d]: what the side making the d-th capture wins if the exchange ends after it
        Span<int> gain = stackalloc int[32];

        if (move.Flag == MoveFlag.EnPassant)
        {
            occupied ^= BitOps.SquareBB(to + (us == Color.White ? -8 : 8));   // the captured pawn
            gain[0] = value[Piece.Pawn];
        }
        else
        {
            gain[0] = move.IsCapture ? value[move.CapturedPiece] : 0;
        }

        int onTarget = move.MovingPiece;   // the piece that can be taken next
        if (move.IsPromotion)
        {
            gain[0] += value[move.PromotionPiece] - value[Piece.Pawn];
            onTarget = move.PromotionPiece;
        }

        BitBoard diagonal = pos.Pieces(Piece.Bishop) | pos.Pieces(Piece.Queen);
        BitBoard straight = pos.Pieces(Piece.Rook) | pos.Pieces(Piece.Queen);
        BitBoard attackers = pos.AttackersTo(to, occupied) & occupied;
        int side = us ^ 1;
        int depth = 0;

        while (true)
        {
            BitBoard own = attackers & pos.ColorPieces(side);
            if (own == 0)
            {
                break;
            }

            // Least valuable attacker
            int piece = Piece.Pawn;
            while ((own & pos.Pieces(piece)) == 0)
            {
                piece++;
            }

            int square = BitOps.Lsb(own & pos.Pieces(piece));

            // Take it off the board: sliders behind it may now see the square
            occupied ^= BitOps.SquareBB(square);
            attackers |= (Attacks.Bishop(to, occupied) & diagonal) | (Attacks.Rook(to, occupied) & straight);
            attackers &= occupied;

            // The king may only capture if nothing can take it back
            if (piece == Piece.King && (attackers & pos.ColorPieces(side ^ 1)) != 0)
            {
                break;
            }

            depth++;
            gain[depth] = value[onTarget] - gain[depth - 1];
            onTarget = piece;
            side ^= 1;
        }

        // Back from the end: each side either stops before its capture or makes it, whichever is better
        while (depth > 0)
        {
            gain[depth - 1] = -Math.Max(-gain[depth - 1], gain[depth]);
            depth--;
        }

        return gain[0];
    }
}
