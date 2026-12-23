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
        int epSquare = pos.EPSquare;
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
            if (BitOps.IsSet(promotionRank, to))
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

    private static void GenerateCastling(in Pos pos, ref MoveList list)
    {
        int us = pos.SideToMove;
        int kingFrom = us == Color.White ? Square.E1 : Square.E8;

        if (CanCastle(in pos, us, shortSide: true))
        {
            list.Add(new Move(kingFrom, kingFrom + 2, Piece.King, flag: MoveFlag.ShortCastle));
        }

        if (CanCastle(in pos, us, shortSide: false))
        {
            list.Add(new Move(kingFrom, kingFrom - 2, Piece.King, flag: MoveFlag.LongCastle));
        }
    }

    // Needs: the right, empty squares between king and rook, king not in check,
    // and the square the king passes over not attacked. The target square is
    // checked by the caller (InCheck after MakeMove), like every other move.
    // (The right implies king and rook on their start squares: see Pos.RemoveImpossibleRights.)
    private static bool CanCastle(in Pos pos, int us, bool shortSide)
    {
        int them = us ^ 1;
        int kingFrom = us == Color.White ? Square.E1 : Square.E8;
        int right = us == Color.White
            ? (shortSide ? Castling.WhiteShortCastle : Castling.WhiteLongCastle)
            : (shortSide ? Castling.BlackShortCastle : Castling.BlackLongCastle);

        if ((pos.CastlingRights & right) == 0)
        {
            return false;
        }

        // Squares between king and rook: f,g (short) or b,c,d (long); passed square: f or d
        BitBoard between = shortSide
            ? BitOps.SquareBB(kingFrom + 1) | BitOps.SquareBB(kingFrom + 2)
            : BitOps.SquareBB(kingFrom - 1) | BitOps.SquareBB(kingFrom - 2) | BitOps.SquareBB(kingFrom - 3);
        int passed = shortSide ? kingFrom + 1 : kingFrom - 1;

        return (pos.Occupied() & between) == 0
            && !pos.IsSquareAttackedBy(them, kingFrom)
            && !pos.IsSquareAttackedBy(them, passed);
    }

    // --- Single move checks (staged move generation) ---
    // A move from the transposition table or a killer was not generated in this position:
    // before it is played it must be checked. IsPseudoLegal(m) is true exactly when
    // the generator would produce m here (the test project checks this on many positions).

    // Builds the full move for a TT move key (from, to, promoted) from the board.
    // Move.None if no such pseudo-legal move exists in this position.
    public static Move MoveFromKey(in Pos pos, int key)
    {
        int from = key & 0x3F;
        int to = (key >> 6) & 0x3F;
        int promoted = (key >> 12) & 7;
        int us = pos.SideToMove;

        if (pos.ColorAt(from) != us)
        {
            return Move.None;
        }

        int piece = pos.PieceAt(from);
        int captured = pos.PieceAt(to);
        int flag = MoveFlag.Normal;

        if (piece == Piece.Pawn)
        {
            int distance = to - from;
            if (distance == 16 || distance == -16)
            {
                flag = MoveFlag.DoublePawnPush;
            }
            else
            if (to == pos.EPSquare && captured == Piece.None && Square.File(from) != Square.File(to))
            {
                flag = MoveFlag.EnPassant;
                captured = Piece.Pawn;
            }
        }
        else
        if (piece == Piece.King)
        {
            if (to - from == 2)
            {
                flag = MoveFlag.ShortCastle;
            }
            else
            if (to - from == -2)
            {
                flag = MoveFlag.LongCastle;
            }
        }

        var move = new Move(from, to, piece, captured, promoted, flag);
        return IsPseudoLegal(in pos, move) ? move : Move.None;
    }

    // True if 'move' (all fields: pieces and flag too) is a pseudo-legal move in 'pos'
    public static bool IsPseudoLegal(in Pos pos, Move move)
    {
        if (move == Move.None)
        {
            return false;
        }

        int us = pos.SideToMove;
        int them = us ^ 1;
        int from = move.From;
        int to = move.To;
        int piece = move.MovingPiece;
        int captured = move.CapturedPiece;
        int promoted = move.PromotionPiece;
        int flag = move.Flag;
        BitBoard occupied = pos.Occupied();

        // Our piece of this type on 'from'
        if (pos.ColorAt(from) != us || pos.PieceAt(from) != piece)
        {
            return false;
        }

        // En passant: the target square is empty, the captured pawn stands behind it
        if (flag == MoveFlag.EnPassant)
        {
            return piece == Piece.Pawn
                && to == pos.EPSquare
                && captured == Piece.Pawn
                && promoted == Piece.None
                && BitOps.IsSet(Attacks.Pawn(us, from), to);
        }

        // The captured piece must be what stands on 'to', and an enemy
        if (pos.PieceAt(to) != captured)
        {
            return false;
        }

        if (captured != Piece.None && pos.ColorAt(to) != them)
        {
            return false;
        }

        if (piece == Piece.Pawn)
        {
            int up = us == Color.White ? 8 : -8;
            BitBoard promotionRank = us == Color.White ? BitOps.Rank8 : BitOps.Rank1;
            bool promotes = BitOps.IsSet(promotionRank, to);

            if (promotes ? promoted < Piece.Knight || promoted > Piece.Queen : promoted != Piece.None)
            {
                return false;
            }

            if (flag == MoveFlag.DoublePawnPush)
            {
                int startRank = us == Color.White ? 1 : 6;
                return captured == Piece.None
                    && Square.Rank(from) == startRank
                    && to == from + 2 * up
                    && !BitOps.IsSet(occupied, from + up);
            }

            if (flag != MoveFlag.Normal)
            {
                return false;
            }

            return captured == Piece.None
                ? to == from + up                                  // push onto an empty square
                : BitOps.IsSet(Attacks.Pawn(us, from), to);       // diagonal capture
        }

        if (promoted != Piece.None)
        {
            return false;
        }

        if (flag == MoveFlag.ShortCastle || flag == MoveFlag.LongCastle)
        {
            int kingFrom = us == Color.White ? Square.E1 : Square.E8;
            bool shortSide = flag == MoveFlag.ShortCastle;
            return piece == Piece.King
                && from == kingFrom
                && to == (shortSide ? kingFrom + 2 : kingFrom - 2)
                && CanCastle(in pos, us, shortSide);
        }

        if (flag != MoveFlag.Normal)
        {
            return false;
        }

        BitBoard targets = piece switch
        {
            Piece.Knight => Attacks.Knight(from),
            Piece.Bishop => Attacks.Bishop(from, occupied),
            Piece.Rook => Attacks.Rook(from, occupied),
            Piece.Queen => Attacks.Queen(from, occupied),
            Piece.King => Attacks.King(from),
            _ => 0
        };
        return BitOps.IsSet(targets, to);
    }
}
