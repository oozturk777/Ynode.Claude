using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;

namespace Ynode.Claude;

// Chess position. A struct: all board data is stored inline (no heap arrays).
//   - Assignment copies the whole position (624 bytes): "Pos b = a;" is a full, independent copy.
//   - Pass it with "ref" to change it or to avoid the copy.
//   - default(Pos) is NOT a valid position; create one with new Pos() or new Pos(fen).
public struct Pos
{
    public const string StartFen = "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1";

    // CastlingRights &= mask[from] & mask[to] after every move.
    // A king or rook leaving its start square, or a rook captured there, removes the right.
    private static readonly int[] castlingMask = CreateCastlingMask();

    // --- Board ---
    private InlineArray6<BitBoard> pieceBB;   // per piece type, both colors
    private InlineArray2<BitBoard> colorBB;   // all white / all black pieces
    private BitBoard pieceAllBB;              // all pieces
    private InlineArray64<int> color64;       // piece color on each square, Color.None if empty
    private InlineArray64<int> piece64;       // piece type on each square, Piece.None if empty
    private InlineArray2<int> kingSquare;     // king square per color, Square.None if no king

    // --- Game state ---
    public int SideToMove { get; private set; }
    public int CastlingRights { get; private set; }
    // Square behind a pawn that just moved two squares (e.g. e3 after e2-e4).
    // Square.None (-1) if no en passant capture target exists.
    public int EPSquare { get; private set; }
    public int FiftyMoveCnt { get; private set; }
    public int FullMoveNumber { get; private set; }
    public ulong HashKey { get; private set; }

    // Start position
    public Pos()
    {
        LoadFen(StartFen);
    }

    public Pos(string fen)
    {
        LoadFen(fen);
    }

    // --- Read access (used by MoveGen and others; inlined by the JIT) ---

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly int ColorAt(int square)
    {
        return color64[square];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly int PieceAt(int square)
    {
        return piece64[square];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly BitBoard Pieces(int piece)
    {
        return pieceBB[piece];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly BitBoard Pieces(int color, int piece)
    {
        return colorBB[color] & pieceBB[piece];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly BitBoard ColorPieces(int color)
    {
        return colorBB[color];
    }

    // All pieces of both colors
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly BitBoard Occupied()
    {
        return pieceAllBB;
    }

    // True if 'color' has a rook or queen, or at least two knights / bishops.
    // With fewer pieces (only pawns, or a single minor piece) zugzwang is common:
    // every move may make things worse, and null move pruning must not be used.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly bool HasNullMoveMaterial(int color)
    {
        ulong pieces = colorBB[color] & ~(pieceBB[Piece.Pawn] | pieceBB[Piece.King]);
        bool heavyPiece = (pieces & (pieceBB[Piece.Rook] | pieceBB[Piece.Queen])) != 0;
        bool twoOrMore = (pieces & (pieces - 1)) != 0;
        return heavyPiece || twoOrMore;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly int KingSquare(int color)
    {
        return kingSquare[color];
    }

    // --- Attacks ---

    // True if any piece of 'color' attacks 'square'.
    // Works backwards from the square: e.g. a knight of 'color' attacks 'square' exactly when
    // a knight standing on 'square' would attack it. Cheap tests first.
    public readonly bool IsSquareAttackedBy(int color, int square)
    {
        BitBoard attackers = colorBB[color];

        // A 'color' pawn attacks 'square' if a pawn of the other color on 'square' would attack the pawn
        if ((Attacks.Pawn(color ^ 1, square) & pieceBB[Piece.Pawn] & attackers) != 0)
        {
            return true;
        }

        if ((Attacks.Knight(square) & pieceBB[Piece.Knight] & attackers) != 0)
        {
            return true;
        }

        if ((Attacks.King(square) & pieceBB[Piece.King] & attackers) != 0)
        {
            return true;
        }

        BitBoard queens = pieceBB[Piece.Queen];
        if ((Attacks.Bishop(square, pieceAllBB) & (pieceBB[Piece.Bishop] | queens) & attackers) != 0)
        {
            return true;
        }

        if ((Attacks.Rook(square, pieceAllBB) & (pieceBB[Piece.Rook] | queens) & attackers) != 0)
        {
            return true;
        }

        return false;
    }

    // All pieces of both colors that attack 'square', with 'occupied' as the board's blockers.
    // Passing an 'occupied' with some pieces taken out reveals the sliders behind them (x-rays);
    // the caller masks the result with 'occupied' to drop the pieces taken out.
    public readonly BitBoard AttackersTo(int square, BitBoard occupied)
    {
        BitBoard queens = pieceBB[Piece.Queen];
        return (Attacks.Pawn(Color.Black, square) & colorBB[Color.White] & pieceBB[Piece.Pawn])
             | (Attacks.Pawn(Color.White, square) & colorBB[Color.Black] & pieceBB[Piece.Pawn])
             | (Attacks.Knight(square) & pieceBB[Piece.Knight])
             | (Attacks.King(square) & pieceBB[Piece.King])
             | (Attacks.Bishop(square, occupied) & (pieceBB[Piece.Bishop] | queens))
             | (Attacks.Rook(square, occupied) & (pieceBB[Piece.Rook] | queens));
    }

    // True if the king of 'color' is attacked.
    // After MakeMove, InCheck(SideToMove ^ 1) tells whether the move left its own king in check.
    public readonly bool InCheck(int color)
    {
        int king = kingSquare[color];
        return king != Square.None && IsSquareAttackedBy(color ^ 1, king);
    }

    public void LoadFen(string fen)
    {
        string[] parts = fen.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 4)
        {
            throw new ArgumentException($"Invalid FEN: {fen}");
        }

        Clear();

        // 1. Piece placement
        LoadBoardStr(parts[0]);

        // 2. Side to move
        SideToMove = parts[1] == "b" ? Color.Black : Color.White;

        // 3. Castling rights
        foreach (char c in parts[2])
        {
            CastlingRights |= c switch
            {
                'K' => Castling.WhiteShortCastle,
                'Q' => Castling.WhiteLongCastle,
                'k' => Castling.BlackShortCastle,
                'q' => Castling.BlackLongCastle,
                _ => Castling.None
            };
        }

        // 4. En passant square ("-" gives Square.None)
        EPSquare = Square.FromName(parts[3]);

        // 5-6. Move counters, optional in some FENs
        FiftyMoveCnt = parts.Length > 4 ? int.Parse(parts[4]) : 0;
        FullMoveNumber = parts.Length > 5 ? int.Parse(parts[5]) : 1;

        // A FEN from outside may claim rights the board cannot have; MoveGen trusts these fields
        RemoveImpossibleRights();

        HashKey = ComputeHash();
    }

    // Drops castling rights whose king or rook is not on its start square,
    // and an en passant square without the pawn that just moved two squares.
    private void RemoveImpossibleRights()
    {
        if (!HasPiece(Color.White, Piece.King, Square.E1))
        {
            CastlingRights &= ~(Castling.WhiteShortCastle | Castling.WhiteLongCastle);
        }

        if (!HasPiece(Color.White, Piece.Rook, Square.H1))
        {
            CastlingRights &= ~Castling.WhiteShortCastle;
        }

        if (!HasPiece(Color.White, Piece.Rook, Square.A1))
        {
            CastlingRights &= ~Castling.WhiteLongCastle;
        }

        if (!HasPiece(Color.Black, Piece.King, Square.E8))
        {
            CastlingRights &= ~(Castling.BlackShortCastle | Castling.BlackLongCastle);
        }

        if (!HasPiece(Color.Black, Piece.Rook, Square.H8))
        {
            CastlingRights &= ~Castling.BlackShortCastle;
        }

        if (!HasPiece(Color.Black, Piece.Rook, Square.A8))
        {
            CastlingRights &= ~Castling.BlackLongCastle;
        }

        if (EPSquare != Square.None)
        {
            // White to move: target on rank 6, black pawn just below it. Black to move: mirrored.
            int them = SideToMove ^ 1;
            int targetRank = SideToMove == Color.White ? 5 : 2;
            int pawnSquare = SideToMove == Color.White ? EPSquare - 8 : EPSquare + 8;
            bool valid = EPSquare / 8 == targetRank
                         && PieceAt(EPSquare) == Piece.None
                         && HasPiece(them, Piece.Pawn, pawnSquare);
            if (!valid)
            {
                EPSquare = Square.None;
            }
        }
    }

    private readonly bool HasPiece(int color, int piece, int square)
    {
        return color64[square] == color && piece64[square] == piece;
    }

    // Full hash from scratch. MakeMove will update HashKey step by step instead;
    // this method is used after LoadFen and to check MakeMove in debug.
    public readonly ulong ComputeHash()
    {
        ulong hash = 0;

        for (int square = 0; square < Square.Count; square++)
        {
            int piece = piece64[square];
            if (piece != Piece.None)
            {
                hash ^= Zobrist.PieceKey(color64[square], piece, square);
            }
        }

        hash ^= Zobrist.CastlingKey(CastlingRights);

        if (EPSquare != Square.None)
        {
            hash ^= Zobrist.EnPassantKey(Square.File(EPSquare));
        }

        if (SideToMove == Color.Black)
        {
            hash ^= Zobrist.SideKey;
        }

        return hash;
    }

    // --- Make / unmake ---

    // Plays a pseudo-legal move. A move that leaves the own king in check is illegal:
    // it is taken back here and false is returned (the position is unchanged).
    // Only a move that returned true is taken back by the caller, with UnmakeMove and this 'undo'.
    public bool MakeMove(Move move, out UnmakeInfo undo)
    {
        DoMove(move, out undo);
        if (InCheck(SideToMove ^ 1))
        {
            UnmakeMove(move, in undo);
            return false;
        }

        return true;
    }

    // Is the pseudo-legal 'move' legal here? (made and taken back: the position does not change)
    public bool IsLegal(Move move)
    {
        if (!MakeMove(move, out UnmakeInfo undo))
        {
            return false;
        }

        UnmakeMove(move, in undo);
        return true;
    }

    // Plays the move on the board, no legality check.
    // 'undo' receives the state that UnmakeMove needs to take the move back.
    private void DoMove(Move move, out UnmakeInfo undo)
    {
        undo = new UnmakeInfo(CastlingRights, EPSquare, FiftyMoveCnt, HashKey);

        int us = SideToMove;
        int them = us ^ 1;
        int from = move.From;
        int to = move.To;
        int piece = move.MovingPiece;
        int flag = move.Flag;
        ulong hash = HashKey;

        // Take the old en passant and castling keys out of the hash
        if (EPSquare != Square.None)
        {
            hash ^= Zobrist.EnPassantKey(Square.File(EPSquare));
        }

        hash ^= Zobrist.CastlingKey(CastlingRights);

        // 1. Capture: remove the captured piece first, so 'to' is empty
        if (move.IsCapture)
        {
            int capturedSquare = CapturedSquare(move, us);
            RemovePiece(capturedSquare);
            hash ^= Zobrist.PieceKey(them, move.CapturedPiece, capturedSquare);
        }

        // 2. Move the piece
        MovePiece(from, to);
        hash ^= Zobrist.PieceKey(us, piece, from) ^ Zobrist.PieceKey(us, piece, to);

        // 3. Castling: the rook moves too
        if (flag == MoveFlag.ShortCastle || flag == MoveFlag.LongCastle)
        {
            CastlingRookSquares(to, out int rookFrom, out int rookTo);
            MovePiece(rookFrom, rookTo);
            hash ^= Zobrist.PieceKey(us, Piece.Rook, rookFrom) ^ Zobrist.PieceKey(us, Piece.Rook, rookTo);
        }

        // 4. Promotion: the pawn on 'to' becomes the new piece
        if (move.IsPromotion)
        {
            int promoted = move.PromotionPiece;
            RemovePiece(to);
            AddPiece(us, promoted, to);
            hash ^= Zobrist.PieceKey(us, Piece.Pawn, to) ^ Zobrist.PieceKey(us, promoted, to);
        }

        // 5. En passant square: only right after a double pawn push
        if (flag == MoveFlag.DoublePawnPush)
        {
            EPSquare = (from + to) / 2;
            hash ^= Zobrist.EnPassantKey(Square.File(EPSquare));
        }
        else
        {
            EPSquare = Square.None;
        }

        // 6. Castling rights
        CastlingRights &= castlingMask[from] & castlingMask[to];
        hash ^= Zobrist.CastlingKey(CastlingRights);

        // 7. Counters
        if (piece == Piece.Pawn || move.IsCapture)
        {
            FiftyMoveCnt = 0;
        }
        else
        {
            FiftyMoveCnt++;
        }

        if (us == Color.Black)
        {
            FullMoveNumber++;
        }

        // 8. Side to move
        SideToMove = them;
        hash ^= Zobrist.SideKey;

        HashKey = hash;
        Debug.Assert(HashKey == ComputeHash(), "MakeMove: incremental hash is wrong");
    }

    // Takes back a move made with MakeMove. 'undo' must be the one MakeMove gave for this move.
    public void UnmakeMove(Move move, in UnmakeInfo undo)
    {
        int us = SideToMove ^ 1;   // the side that made the move
        int them = SideToMove;
        int from = move.From;
        int to = move.To;
        int flag = move.Flag;

        SideToMove = us;
        if (us == Color.Black)
        {
            FullMoveNumber--;
        }

        // Reverse order of MakeMove
        if (move.IsPromotion)
        {
            RemovePiece(to);
            AddPiece(us, Piece.Pawn, to);
        }

        if (flag == MoveFlag.ShortCastle || flag == MoveFlag.LongCastle)
        {
            CastlingRookSquares(to, out int rookFrom, out int rookTo);
            MovePiece(rookTo, rookFrom);
        }

        MovePiece(to, from);

        if (move.IsCapture)
        {
            AddPiece(them, move.CapturedPiece, CapturedSquare(move, us));
        }

        CastlingRights = undo.CastlingRights;
        EPSquare = undo.EPSquare;
        FiftyMoveCnt = undo.FiftyMoveCnt;
        HashKey = undo.HashKey;
    }

    // Null move ("pass"): only the side to move changes. Used by null move pruning, never legal in a game.
    // - the en passant right is lost
    // - FiftyMoveCnt = 0: a pass is not a real move, so repetition detection must not look back across it
    public void MakeNullMove(out UnmakeInfo undo)
    {
        undo = new UnmakeInfo(CastlingRights, EPSquare, FiftyMoveCnt, HashKey);
        ulong hash = HashKey;

        if (EPSquare != Square.None)
        {
            hash ^= Zobrist.EnPassantKey(Square.File(EPSquare));
            EPSquare = Square.None;
        }

        FiftyMoveCnt = 0;
        SideToMove ^= 1;
        hash ^= Zobrist.SideKey;

        HashKey = hash;
        Debug.Assert(HashKey == ComputeHash(), "MakeNullMove: incremental hash is wrong");
    }

    public void UnmakeNullMove(in UnmakeInfo undo)
    {
        SideToMove ^= 1;
        EPSquare = undo.EPSquare;
        FiftyMoveCnt = undo.FiftyMoveCnt;
        HashKey = undo.HashKey;
    }

    // Square of the captured piece: 'to', except en passant (one rank behind 'to')
    private static int CapturedSquare(Move move, int us)
    {
        if (move.Flag != MoveFlag.EnPassant)
        {
            return move.To;
        }

        return us == Color.White ? move.To - 8 : move.To + 8;
    }

    // Rook squares for a castling move, from the king's target square
    private static void CastlingRookSquares(int kingTo, out int rookFrom, out int rookTo)
    {
        switch (kingTo)
        {
            case Square.G1: rookFrom = Square.H1; rookTo = Square.F1; break;
            case Square.C1: rookFrom = Square.A1; rookTo = Square.D1; break;
            case Square.G8: rookFrom = Square.H8; rookTo = Square.F8; break;
            case Square.C8: rookFrom = Square.A8; rookTo = Square.D8; break;
            default: throw new ArgumentException($"Not a castling target: {Square.ToName(kingTo)}");
        }
    }

    private static int[] CreateCastlingMask()
    {
        var mask = new int[Square.Count];
        Array.Fill(mask, Castling.All);

        mask[Square.E1] &= ~(Castling.WhiteShortCastle | Castling.WhiteLongCastle);
        mask[Square.H1] &= ~Castling.WhiteShortCastle;
        mask[Square.A1] &= ~Castling.WhiteLongCastle;
        mask[Square.E8] &= ~(Castling.BlackShortCastle | Castling.BlackLongCastle);
        mask[Square.H8] &= ~Castling.BlackShortCastle;
        mask[Square.A8] &= ~Castling.BlackLongCastle;

        return mask;
    }

    private void LoadBoardStr(string boardStr)
    {
        // Remove rank separators
        boardStr = boardStr.Replace("/", "");

        // Expand each digit into that many '#' characters (empty squares)
        boardStr = boardStr.Replace("1", "#");
        boardStr = boardStr.Replace("2", "##");
        boardStr = boardStr.Replace("3", "###");
        boardStr = boardStr.Replace("4", "####");
        boardStr = boardStr.Replace("5", "#####");
        boardStr = boardStr.Replace("6", "######");
        boardStr = boardStr.Replace("7", "#######");
        boardStr = boardStr.Replace("8", "########");

        if (boardStr.Length != Square.Count)
        {
            throw new ArgumentException($"Invalid FEN board: {boardStr.Length} squares (should be {Square.Count})");
        }

        // FEN lists squares from a8 to h1; i ^ 56 flips the rank to our a1 = 0 layout
        for (int i = 0; i < Square.Count; i++)
        {
            char c = boardStr[i];
            if (c == '#')
            {
                continue;
            }

            int piece = Piece.PieceFromFenChar(c, out int color);
            if (piece == Piece.None)
            {
                throw new ArgumentException($"Invalid FEN board: unknown piece '{c}'");
            }

            AddPiece(color, piece, i ^ 56);
        }
    }

    public readonly string ToFen()
    {
        var sb = new StringBuilder();

        for (int rank = 7; rank >= 0; rank--)
        {
            int empty = 0;
            for (int file = 0; file < 8; file++)
            {
                int square = Square.Make(file, rank);
                int piece = piece64[square];
                if (piece == Piece.None)
                {
                    empty++;
                    continue;
                }

                if (empty > 0)
                {
                    sb.Append(empty);
                    empty = 0;
                }

                sb.Append(Piece.ToFenChar(color64[square], piece));
            }

            if (empty > 0)
            {
                sb.Append(empty);
            }

            if (rank > 0)
            {
                sb.Append('/');
            }
        }

        sb.Append(SideToMove == Color.White ? " w " : " b ");

        if (CastlingRights == Castling.None)
        {
            sb.Append('-');
        }
        else
        {
            if ((CastlingRights & Castling.WhiteShortCastle) != 0)
            {
                sb.Append('K');
            }

            if ((CastlingRights & Castling.WhiteLongCastle) != 0)
            {
                sb.Append('Q');
            }

            if ((CastlingRights & Castling.BlackShortCastle) != 0)
            {
                sb.Append('k');
            }

            if ((CastlingRights & Castling.BlackLongCastle) != 0)
            {
                sb.Append('q');
            }
        }

        sb.Append(' ').Append(Square.ToName(EPSquare));
        sb.Append(' ').Append(FiftyMoveCnt);
        sb.Append(' ').Append(FullMoveNumber);

        return sb.ToString();
    }

    public readonly void Print()
    {
        Console.WriteLine();
        for (int rank = 7; rank >= 0; rank--)
        {
            Console.Write($" {rank + 1}  ");
            for (int file = 0; file < 8; file++)
            {
                int square = Square.Make(file, rank);
                Console.Write($"{Piece.ToFenChar(color64[square], piece64[square])} ");
            }
            Console.WriteLine();
        }
        Console.WriteLine("    a b c d e f g h");
        Console.WriteLine();
        Console.WriteLine($"FEN:  {ToFen()}");
        Console.WriteLine($"Hash: {HashKey:X16}");
    }

    // --- Low-level board changes: every board change goes through these ---

    private void AddPiece(int color, int piece, int square)
    {
        BitOps.SetBit(ref pieceBB[piece], square);
        BitOps.SetBit(ref colorBB[color], square);
        BitOps.SetBit(ref pieceAllBB, square);
        color64[square] = color;
        piece64[square] = piece;

        if (piece == Piece.King)
        {
            kingSquare[color] = square;
        }
    }

    private void RemovePiece(int square)
    {
        int color = color64[square];
        int piece = piece64[square];
        BitOps.ClearBit(ref pieceBB[piece], square);
        BitOps.ClearBit(ref colorBB[color], square);
        BitOps.ClearBit(ref pieceAllBB, square);
        color64[square] = Color.None;
        piece64[square] = Piece.None;

        if (piece == Piece.King)
        {
            kingSquare[color] = Square.None;
        }
    }

    // 'to' must be empty; captures call RemovePiece first
    private void MovePiece(int from, int to)
    {
        int color = color64[from];
        int piece = piece64[from];
        BitOps.MoveBit(ref pieceBB[piece], from, to);
        BitOps.MoveBit(ref colorBB[color], from, to);
        BitOps.MoveBit(ref pieceAllBB, from, to);
        color64[from] = Color.None;
        piece64[from] = Piece.None;
        color64[to] = color;
        piece64[to] = piece;

        if (piece == Piece.King)
        {
            kingSquare[color] = to;
        }
    }

    private void Clear()
    {
        pieceBB = default;
        colorBB = default;
        ((Span<int>)color64).Fill(Color.None);
        ((Span<int>)piece64).Fill(Piece.None);
        ((Span<int>)kingSquare).Fill(Square.None);
        pieceAllBB = 0;
        SideToMove = Color.White;
        CastlingRights = Castling.None;
        EPSquare = Square.None;
        FiftyMoveCnt = 0;
        FullMoveNumber = 1;
        HashKey = 0;
    }
}
