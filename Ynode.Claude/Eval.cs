using System.Runtime.CompilerServices;

namespace Ynode.Claude;

// Hand-made evaluation: material + piece-square tables.
// The tables are not typed in by hand: they are built from a few simple rules (BuildTables),
// so every number can be traced back to a rule.
// The score is in centipawns, from the side to move's point of view
// (positive = good for the side to move), as negamax expects.
public static class Eval
{
    // Indexed by Piece (Pawn..King). The king has no material value.
    public static readonly int[] PieceValue = { 100, 320, 330, 500, 900, 0 };

    // Game phase from the pieces on the board (pawns and kings do not count):
    // knight 1, bishop 1, rook 2, queen 4 -> start position = 4*1 + 4*1 + 4*2 + 2*4 = 24
    private static readonly int[] phaseWeight = { 0, 1, 1, 2, 4, 0 };
    private const int MaxPhase = 4 * 1 + 4 * 1 + 4 * 2 + 2 * 4;

    // [piece * Square.Count + square], from white's point of view (black uses square ^ 56).
    // The king entry is its middlegame table; kingEndgame is blended in as pieces come off.
    private static readonly int[] pieceSquare = new int[Piece.Count * Square.Count];
    private static readonly int[] kingEndgame = new int[Square.Count];

    static Eval()
    {
        BuildTables();
    }

    // Datagen generation 0: material only (the piece values, nothing about where the pieces stand).
    // Set once at the start of a datagen process; normal play leaves it false.
    public static bool MaterialOnly;

    // Datagen: a small pseudo-random amount (±NoiseRange cp) per position, from its hash key and
    // NoiseSeed (new for every game). It carries no chess knowledge: it only breaks the ties between
    // moves that material alone cannot tell apart, so the games do not shuffle into repetitions.
    // The same position always gets the same amount within a game, so the search stays consistent.
    public static ulong NoiseSeed;
    private const int NoiseRange = 20;

    public static int Evaluate(in Pos pos)
    {
        if (MaterialOnly)
        {
            return Material(in pos) + Noise(pos.HashKey);
        }

        if (NnueEval.IsLoaded)
        {
            return NnueEval.Evaluate(in pos);
        }

        int white = 0;     // score for white (material + tables, without the king)
        int kingMiddle = 0;  // king table terms, white minus black
        int kingEnd = 0;
        int phase = 0;

        for (int color = Color.White; color <= Color.Black; color++)
        {
            int sign = color == Color.White ? 1 : -1;
            int flip = color == Color.White ? 0 : 56;   // black reads the tables upside down

            for (int piece = Piece.Pawn; piece < Piece.King; piece++)
            {
                BitBoard pieces = pos.Pieces(color, piece);
                phase += BitOps.PopCount(pieces) * phaseWeight[piece];

                int tableBase = piece * Square.Count;
                while (pieces != 0)
                {
                    int square = BitOps.PopLsb(ref pieces) ^ flip;
                    white += sign * (PieceValue[piece] + pieceSquare[tableBase + square]);
                }
            }

            BitBoard king = pos.Pieces(color, Piece.King);
            if (king != 0)
            {
                int square = BitOps.Lsb(king) ^ flip;
                kingMiddle += sign * pieceSquare[Piece.King * Square.Count + square];
                kingEnd += sign * kingEndgame[square];
            }
        }

        // Full board: middlegame king table only; no pieces left: endgame table only
        phase = Math.Min(phase, MaxPhase);
        white += (kingMiddle * phase + kingEnd * (MaxPhase - phase)) / MaxPhase;

        return pos.SideToMove == Color.White ? white : -white;
    }

    // --- Table rules ---

    private static void BuildTables()
    {
        // Pawn: bonus by rank (index = rank 1..8); never on ranks 1 and 8
        int[] pawnRankBonus = { 0, 0, 5, 10, 20, 35, 60, 0 };

        for (int square = 0; square < Square.Count; square++)
        {
            int file = square & 7;
            int rank = square >> 3;           // 0 = rank 1
            int d = CenterDistance(file, rank);   // 0 on d4/e4/d5/e5, 3 in the corners

            // Pawn: advancing is good; central pawns on ranks 4-5 a bit more
            int pawn = pawnRankBonus[rank];
            if ((file == 3 || file == 4) && (rank == 3 || rank == 4))
            {
                pawn += 10;
            }

            // Knight: strong in the center, weak on the rim
            int knight = 15 - 10 * d;

            // Bishop: same idea, weaker effect
            int bishop = 10 - 5 * d;

            // Rook: the 7th rank
            int rook = rank == 6 ? 15 : 0;

            // Queen: slight pull to the center
            int queen = 5 - 3 * d;

            // King, middlegame: stay home, best on the castled squares b1/c1/g1
            int kingMiddle = -15 * Math.Min(rank, 6);
            if (rank == 0 && (file == 1 || file == 2 || file == 6))
            {
                kingMiddle = 20;
            }

            // King, endgame: walk to the center
            int kingEnd = 15 - 10 * d;

            pieceSquare[Piece.Pawn * Square.Count + square] = pawn;
            pieceSquare[Piece.Knight * Square.Count + square] = knight;
            pieceSquare[Piece.Bishop * Square.Count + square] = bishop;
            pieceSquare[Piece.Rook * Square.Count + square] = rook;
            pieceSquare[Piece.Queen * Square.Count + square] = queen;
            pieceSquare[Piece.King * Square.Count + square] = kingMiddle;
            kingEndgame[square] = kingEnd;
        }
    }

    // Chebyshev distance to the nearest of d4, e4, d5, e5: 0 in the center, 3 in the corners
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int CenterDistance(int file, int rank)
    {
        int fileDistance = Math.Max(3 - file, file - 4);
        int rankDistance = Math.Max(3 - rank, rank - 4);
        return Math.Max(fileDistance, rankDistance);
    }

    // Debug: one table as an 8x8 grid, rank 8 on top
    // -NoiseRange .. +NoiseRange, spread evenly (golden-ratio multiplier mixes the bits of the key)
    private static int Noise(ulong key)
    {
        ulong mixed = (key ^ NoiseSeed) * 0x9E3779B97F4A7C15UL;
        return (int)((mixed >> 32) % (2 * NoiseRange + 1)) - NoiseRange;
    }

    // Material balance from the side to move's point of view
    private static int Material(in Pos pos)
    {
        int white = 0;
        for (int piece = Piece.Pawn; piece < Piece.King; piece++)
        {
            int count = BitOps.PopCount(pos.Pieces(Color.White, piece)) - BitOps.PopCount(pos.Pieces(Color.Black, piece));
            white += count * PieceValue[piece];
        }

        return pos.SideToMove == Color.White ? white : -white;
    }

    public static string TableToString(int piece, bool endgame = false)
    {
        var text = new System.Text.StringBuilder();
        for (int rank = 7; rank >= 0; rank--)
        {
            for (int file = 0; file < 8; file++)
            {
                int square = rank * 8 + file;
                int value = endgame ? kingEndgame[square] : pieceSquare[piece * Square.Count + square];
                text.Append($"{value,5}");
            }
            text.AppendLine();
        }
        return text.ToString();
    }
}
