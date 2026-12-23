global using BitBoard = System.UInt64;

namespace Ynode.Claude;

public static class Color
{
    public const int White = 0;
    public const int Black = 1;
    public const int None = 2;

    public const int Count = 2;   // White, Black
}

public static class Piece
{
    public const int Pawn = 0;
    public const int Knight = 1;
    public const int Bishop = 2;
    public const int Rook = 3;
    public const int Queen = 4;
    public const int King = 5;
    public const int None = 6;

    public const int Count = 6;   // Pawn .. King

    // A piece together with its color, 0..11: white pawn .. white king, black pawn .. black king
    public const int ColoredCount = Color.Count * Count;

    public static int WithColor(int color, int piece)
    {
        return color * Count + piece;
    }

    // Index in these strings == piece value
    private const string WhiteFenChars = "PNBRQK";
    private const string BlackFenChars = "pnbrqk";

    public static char ToFenChar(int color, int piece)
    {
        if (piece == None)
        {
            return '.';
        }

        return color == Color.White ? WhiteFenChars[piece] : BlackFenChars[piece];
    }

    // 'p' -> Pawn, color = Black; unknown character -> None
    public static int PieceFromFenChar(char c, out int color)
    {
        int index = WhiteFenChars.IndexOf(c);
        if (index >= 0)
        {
            color = Color.White;
            return index;
        }

        index = BlackFenChars.IndexOf(c);
        color = Color.Black;
        return index >= 0 ? index : None;
    }
}

// Castling rights as bit flags
public static class Castling
{
    public const int None = 0;
    public const int WhiteShortCastle = 1;
    public const int WhiteLongCastle = 2;
    public const int BlackShortCastle = 4;
    public const int BlackLongCastle = 8;
    public const int All = 15;

    public const int Count = All + 1;   // every combination of the four flags: 0..15
}
