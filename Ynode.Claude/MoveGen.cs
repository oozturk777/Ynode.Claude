namespace Ynode.Claude;

// Pseudo-legal move generation. Stateless: reads the position, fills the list.
// Moves may leave the own king in check: after MakeMove, reject the move if InCheck(SideToMove ^ 1).
// Exception: castling is only generated when the king is not in check and does not
// pass through an attacked square (InCheck after the move covers the target square).
//
// Moves are split into two disjoint groups:
//   Noisy: all captures (en passant included) and ALL promotions, also without capture.
//          This is what quiescence search uses.
//   Quiet: everything else (normal moves, pawn pushes without promotion, castling).
// Noisy + Quiet = all pseudo-legal moves.
//
// The position is passed with "in": by address, read-only, no copy.
public static class MoveGen
{
    public static void GenerateAll(in Pos pos, ref MoveList list)
    {
        GenerateNoisy(in pos, ref list);
        GenerateQuiet(in pos, ref list);
    }

    public static void GenerateNoisy(in Pos pos, ref MoveList list)
    {
        BitBoard enemies = pos.ColorPieces(pos.SideToMove ^ 1);

        GeneratePawnNoisy(in pos, ref list);
        GeneratePieceMoves(in pos, ref list, enemies);
    }

    public static void GenerateQuiet(in Pos pos, ref MoveList list)
    {
        BitBoard empty = ~pos.Occupied();

        GeneratePawnQuiet(in pos, ref list);
        GeneratePieceMoves(in pos, ref list, empty);
        GenerateCastling(in pos, ref list);
    }

    // --- Pawns ---

    // Pawn targets are computed for all pawns at once (shifted bitboards);
    // the from square is then to - offset.
    private static void GeneratePawnNoisy(in Pos pos, ref MoveList list)
    {
        int us = pos.SideToMove;
        int them = us ^ 1;
        int up = us == Color.White ? 8 : -8;
        BitBoard pawns = pos.Pieces(us, Piece.Pawn);
        BitBoard enemies = pos.ColorPieces(them);
        BitBoard promotionRank = us == Color.White ? BitOps.Rank8 : BitOps.Rank1;

        // Captures towards the a-file (west) and the h-file (east)
        BitBoard captureWest = (us == Color.White ? BitOps.NorthWest(pawns) : BitOps.SouthWest(pawns)) & enemies;
        BitBoard captureEast = (us == Color.White ? BitOps.NorthEast(pawns) : BitOps.SouthEast(pawns)) & enemies;
        AddPawnCaptures(in pos, ref list, captureWest, up - 1, promotionRank);
        AddPawnCaptures(in pos, ref list, captureEast, up + 1, promotionRank);

        // Promotions without capture
        BitBoard promotionPushes = Shift(pawns, up) & ~pos.Occupied() & promotionRank;
        while (promotionPushes != 0)
        {
            int to = BitOps.PopLsb(ref promotionPushes);
            AddPromotions(ref list, to - up, to, Piece.None);
        }

        // En passant: our pawns that attack the en passant square
        int epSquare = pos.EnPassantSquare;
        if (epSquare != Square.None)
        {
            BitBoard attackers = Attacks.Pawn(them, epSquare) & pawns;
            while (attackers != 0)
            {
                int from = BitOps.PopLsb(ref attackers);
                list.Add(new Move(from, epSquare, Piece.Pawn, Piece.Pawn, flag: MoveFlag.EnPassant));
            }
        }
    }

    private static void GeneratePawnQuiet(in Pos pos, ref MoveList list)
    {
        int us = pos.SideToMove;
        int up = us == Color.White ? 8 : -8;
        BitBoard pawns = pos.Pieces(us, Piece.Pawn);
        BitBoard empty = ~pos.Occupied();
        BitBoard promotionRank = us == Color.White ? BitOps.Rank8 : BitOps.Rank1;
        BitBoard doublePushRank = us == Color.White ? BitOps.Rank4 : BitOps.Rank5;   // target rank

        BitBoard singlePushes = Shift(pawns, up) & empty;
        BitBoard doublePushes = Shift(singlePushes, up) & empty & doublePushRank;
        singlePushes &= ~promotionRank;   // promotions are noisy

        while (singlePushes != 0)
        {
            int to = BitOps.PopLsb(ref singlePushes);
            list.Add(new Move(to - up, to, Piece.Pawn));
        }
        while (doublePushes != 0)
        {
            int to = BitOps.PopLsb(ref doublePushes);
            list.Add(new Move(to - 2 * up, to, Piece.Pawn, flag: MoveFlag.DoublePawnPush));
        }
    }

    // 'offset' = to - from for every bit in 'targets'
    private static void AddPawnCaptures(in Pos pos, ref MoveList list, BitBoard targets, int offset, BitBoard promotionRank)
    {
        while (targets != 0)
        {
            int to = BitOps.PopLsb(ref targets);
            int from = to - offset;
            int captured = pos.PieceAt(to);
            if (BitOps.GetBit(promotionRank, to))
            {
                AddPromotions(ref list, from, to, captured);
            }
            else
            {
                list.Add(new Move(from, to, Piece.Pawn, captured));
            }
        }
    }

    private static void AddPromotions(ref MoveList list, int from, int to, int captured)
    {
        list.Add(new Move(from, to, Piece.Pawn, captured, Piece.Queen));
        list.Add(new Move(from, to, Piece.Pawn, captured, Piece.Rook));
        list.Add(new Move(from, to, Piece.Pawn, captured, Piece.Bishop));
        list.Add(new Move(from, to, Piece.Pawn, captured, Piece.Knight));
    }

    // Shift towards the opponent: +8 for White, -8 for Black
    private static BitBoard Shift(BitBoard bb, int up)
    {
        return up > 0 ? bb << up : bb >> -up;
    }

    // --- Knight, bishop, rook, queen, king ---

    // 'targets' = enemy pieces (noisy) or empty squares (quiet)
    private static void GeneratePieceMoves(in Pos pos, ref MoveList list, BitBoard targets)
    {
        int us = pos.SideToMove;
        BitBoard occupied = pos.Occupied();

        BitBoard knights = pos.Pieces(us, Piece.Knight);
        while (knights != 0)
        {
            int from = BitOps.PopLsb(ref knights);
            AddMoves(in pos, ref list, from, Piece.Knight, Attacks.Knight(from) & targets);
        }

        BitBoard bishops = pos.Pieces(us, Piece.Bishop);
        while (bishops != 0)
        {
            int from = BitOps.PopLsb(ref bishops);
            AddMoves(in pos, ref list, from, Piece.Bishop, Attacks.Bishop(from, occupied) & targets);
        }

        BitBoard rooks = pos.Pieces(us, Piece.Rook);
        while (rooks != 0)
        {
            int from = BitOps.PopLsb(ref rooks);
            AddMoves(in pos, ref list, from, Piece.Rook, Attacks.Rook(from, occupied) & targets);
        }

        BitBoard queens = pos.Pieces(us, Piece.Queen);
        while (queens != 0)
        {
            int from = BitOps.PopLsb(ref queens);
            AddMoves(in pos, ref list, from, Piece.Queen, Attacks.Queen(from, occupied) & targets);
        }

        int king = pos.KingSquare(us);
        if (king != Square.None)
        {
            AddMoves(in pos, ref list, king, Piece.King, Attacks.King(king) & targets);
        }
    }

    // Captured piece is read from the board: Piece.None for empty target squares
    private static void AddMoves(in Pos pos, ref MoveList list, int from, int piece, BitBoard targets)
    {
        while (targets != 0)
        {
            int to = BitOps.PopLsb(ref targets);
            list.Add(new Move(from, to, piece, pos.PieceAt(to)));
        }
    }

    // --- Castling ---

    // Needs: the right, empty squares between king and rook, king not in check,
    // and the square the king passes over not attacked. The target square is
    // checked by the caller (InCheck after MakeMove), like every other move.
    private static void GenerateCastling(in Pos pos, ref MoveList list)
    {
        int us = pos.SideToMove;
        int them = us ^ 1;
        int rights = pos.CastlingRights;
        BitBoard occupied = pos.Occupied();

        if (us == Color.White)
        {
            if ((rights & Castling.WhiteShortCastle) != 0
                && (occupied & (BitOps.SquareBB(Square.F1) | BitOps.SquareBB(Square.G1))) == 0
                && !pos.IsSquareAttackedBy(them, Square.E1)
                && !pos.IsSquareAttackedBy(them, Square.F1))
            {
                list.Add(new Move(Square.E1, Square.G1, Piece.King, flag: MoveFlag.ShortCastle));
            }
            if ((rights & Castling.WhiteLongCastle) != 0
                && (occupied & (BitOps.SquareBB(Square.B1) | BitOps.SquareBB(Square.C1) | BitOps.SquareBB(Square.D1))) == 0
                && !pos.IsSquareAttackedBy(them, Square.E1)
                && !pos.IsSquareAttackedBy(them, Square.D1))
            {
                list.Add(new Move(Square.E1, Square.C1, Piece.King, flag: MoveFlag.LongCastle));
            }
        }
        else
        {
            if ((rights & Castling.BlackShortCastle) != 0
                && (occupied & (BitOps.SquareBB(Square.F8) | BitOps.SquareBB(Square.G8))) == 0
                && !pos.IsSquareAttackedBy(them, Square.E8)
                && !pos.IsSquareAttackedBy(them, Square.F8))
            {
                list.Add(new Move(Square.E8, Square.G8, Piece.King, flag: MoveFlag.ShortCastle));
            }
            if ((rights & Castling.BlackLongCastle) != 0
                && (occupied & (BitOps.SquareBB(Square.B8) | BitOps.SquareBB(Square.C8) | BitOps.SquareBB(Square.D8))) == 0
                && !pos.IsSquareAttackedBy(them, Square.E8)
                && !pos.IsSquareAttackedBy(them, Square.D8))
            {
                list.Add(new Move(Square.E8, Square.C8, Piece.King, flag: MoveFlag.LongCastle));
            }
        }
    }
}
