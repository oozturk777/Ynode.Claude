namespace Ynode.Claude;

public static class Square
{
    public const int A1 = 0;
    public const int B1 = 1;
    public const int C1 = 2;
    public const int D1 = 3;
    public const int E1 = 4;
    public const int F1 = 5;
    public const int G1 = 6;
    public const int H1 = 7;

    public const int A2 = 8;
    public const int B2 = 9;
    public const int C2 = 10;
    public const int D2 = 11;
    public const int E2 = 12;
    public const int F2 = 13;
    public const int G2 = 14;
    public const int H2 = 15;

    public const int A3 = 16;
    public const int B3 = 17;
    public const int C3 = 18;
    public const int D3 = 19;
    public const int E3 = 20;
    public const int F3 = 21;
    public const int G3 = 22;
    public const int H3 = 23;

    public const int A4 = 24;
    public const int B4 = 25;
    public const int C4 = 26;
    public const int D4 = 27;
    public const int E4 = 28;
    public const int F4 = 29;
    public const int G4 = 30;
    public const int H4 = 31;

    public const int A5 = 32;
    public const int B5 = 33;
    public const int C5 = 34;
    public const int D5 = 35;
    public const int E5 = 36;
    public const int F5 = 37;
    public const int G5 = 38;
    public const int H5 = 39;

    public const int A6 = 40;
    public const int B6 = 41;
    public const int C6 = 42;
    public const int D6 = 43;
    public const int E6 = 44;
    public const int F6 = 45;
    public const int G6 = 46;
    public const int H6 = 47;

    public const int A7 = 48;
    public const int B7 = 49;
    public const int C7 = 50;
    public const int D7 = 51;
    public const int E7 = 52;
    public const int F7 = 53;
    public const int G7 = 54;
    public const int H7 = 55;

    public const int A8 = 56;
    public const int B8 = 57;
    public const int C8 = 58;
    public const int D8 = 59;
    public const int E8 = 60;
    public const int F8 = 61;
    public const int G8 = 62;
    public const int H8 = 63;
    public const int None = -1;
    public const int Count = 64;
    public const int FileCount = 8;   // a..h
    public const int RankCount = 8;   // 1..8

    // Index == square
    private static readonly string[] Names =
    {
        "a1", "b1", "c1", "d1", "e1", "f1", "g1", "h1",
        "a2", "b2", "c2", "d2", "e2", "f2", "g2", "h2",
        "a3", "b3", "c3", "d3", "e3", "f3", "g3", "h3",
        "a4", "b4", "c4", "d4", "e4", "f4", "g4", "h4",
        "a5", "b5", "c5", "d5", "e5", "f5", "g5", "h5",
        "a6", "b6", "c6", "d6", "e6", "f6", "g6", "h6",
        "a7", "b7", "c7", "d7", "e7", "f7", "g7", "h7",
        "a8", "b8", "c8", "d8", "e8", "f8", "g8", "h8",
    };

    public static int File(int square)
    {
        return square & 7;
    }

    public static int Rank(int square)
    {
        return square >> 3;
    }

    public static int Make(int file, int rank)
    {
        return rank * FileCount + file;
    }

    public static string ToName(int square)
    {
        if (square == None)
        {
            return "-";
        }

        return Names[square];
    }

    // "e4" -> 28, anything invalid (including "-") -> None
    public static int FromName(string name)
    {
        if (name.Length != 2)
        {
            return None;
        }

        int file = name[0] - 'a';
        int rank = name[1] - '1';
        if (file < 0 || file > 7 || rank < 0 || rank > 7)
        {
            return None;
        }

        return Make(file, rank);
    }
}
