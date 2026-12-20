using System.Numerics;
using System.Runtime.CompilerServices;

namespace Ynode.Claude;

public static class BitOps
{
    public const BitBoard Empty = 0;
    public const BitBoard All = ~0UL;

    public const BitBoard FileA = 0x0101010101010101UL;
    public const BitBoard FileB = 0x0202020202020202UL;
    public const BitBoard FileC = 0x0404040404040404UL;
    public const BitBoard FileD = 0x0808080808080808UL;
    public const BitBoard FileE = 0x1010101010101010UL;
    public const BitBoard FileF = 0x2020202020202020UL;
    public const BitBoard FileG = 0x4040404040404040UL;
    public const BitBoard FileH = 0x8080808080808080UL;

    public const BitBoard Rank1 = 0x00000000000000FFUL;
    public const BitBoard Rank2 = 0x000000000000FF00UL;
    public const BitBoard Rank3 = 0x0000000000FF0000UL;
    public const BitBoard Rank4 = 0x00000000FF000000UL;
    public const BitBoard Rank5 = 0x000000FF00000000UL;
    public const BitBoard Rank6 = 0x0000FF0000000000UL;
    public const BitBoard Rank7 = 0x00FF000000000000UL;
    public const BitBoard Rank8 = 0xFF00000000000000UL;

    // --- Single square ---

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static BitBoard SquareBB(int square)
    {
        return 1UL << square;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool GetBit(BitBoard bb, int square)
    {
        return ((bb >> square) & 1) != 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SetBit(ref BitBoard bb, int square)
    {
        bb |= 1UL << square;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ClearBit(ref BitBoard bb, int square)
    {
        bb &= ~(1UL << square);
    }

    // Moves a bit from 'from' to 'to'; 'from' must be set and 'to' must be clear
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void MoveBit(ref BitBoard bb, int from, int to)
    {
        bb ^= SquareBB(from) | SquareBB(to);
    }

    // --- Counting and scanning (hardware instructions) ---

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int PopCount(BitBoard bb)
    {
        return BitOperations.PopCount(bb);
    }

    // Lowest set square; bb must not be empty
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Lsb(BitBoard bb)
    {
        return BitOperations.TrailingZeroCount(bb);
    }

    // Highest set square; bb must not be empty
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Msb(BitBoard bb)
    {
        return 63 - BitOperations.LeadingZeroCount(bb);
    }

    // Returns the lowest set square and clears it; bb must not be empty
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int PopLsb(ref BitBoard bb)
    {
        int square = BitOperations.TrailingZeroCount(bb);
        bb &= bb - 1;
        return square;
    }

    // --- Shifts (edge files masked so bits don't wrap around) ---

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static BitBoard North(BitBoard bb)
    {
        return bb << 8;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static BitBoard South(BitBoard bb)
    {
        return bb >> 8;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static BitBoard East(BitBoard bb)
    {
        return (bb & ~FileH) << 1;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static BitBoard West(BitBoard bb)
    {
        return (bb & ~FileA) >> 1;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static BitBoard NorthEast(BitBoard bb)
    {
        return (bb & ~FileH) << 9;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static BitBoard NorthWest(BitBoard bb)
    {
        return (bb & ~FileA) << 7;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static BitBoard SouthEast(BitBoard bb)
    {
        return (bb & ~FileH) >> 7;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static BitBoard SouthWest(BitBoard bb)
    {
        return (bb & ~FileA) >> 9;
    }

    // --- Debug ---

    public static void Print(BitBoard bb)
    {
        Console.WriteLine();
        for (int rank = 7; rank >= 0; rank--)
        {
            Console.Write($" {rank + 1}  ");
            for (int file = 0; file < 8; file++)
            {
                Console.Write(GetBit(bb, Square.Make(file, rank)) ? "x " : ". ");
            }
            Console.WriteLine();
        }
        Console.WriteLine("    a b c d e f g h");
        Console.WriteLine();
        Console.WriteLine($"BitBoard: 0x{bb:X16}");
    }
}
