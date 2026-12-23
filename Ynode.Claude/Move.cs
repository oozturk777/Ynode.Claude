using System.Runtime.CompilerServices;

namespace Ynode.Claude;

// Special move type stored in bits 21-23 of a Move.
// Captures and promotions are not flags: see CapturedPiece / PromotionPiece.
public static class MoveFlag
{
    public const int Normal = 0;
    public const int DoublePawnPush = 1;
    public const int ShortCastle = 2;
    public const int LongCastle = 3;
    public const int EnPassant = 4;
}

// 32-bit move:
//   bits  0- 5  from
//   bits  6-11  to
//   bits 12-14  promoted piece  (Piece.None if no promotion)
//   bits 15-17  moving piece
//   bits 18-20  captured piece  (Piece.None if no capture)
//   bits 21-23  flag            (MoveFlag)
// Bits 0-14 (from, to, promoted) identify a move uniquely within a position.
public readonly struct Move
{
    // All bits zero: equals default(Move), so new Move arrays start as None.
    // Do not read piece fields of None.
    public static readonly Move None = default;

    private readonly uint data;

    public Move(int from, int to, int piece,
                int captured = Piece.None,
                int promoted = Piece.None,
                int flag = MoveFlag.Normal)
    {
        data = (uint)(from
                    | (to << 6)
                    | (promoted << 12)
                    | (piece << 15)
                    | (captured << 18)
                    | (flag << 21));
    }

    public int From
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get
        {
            return (int)(data & 0x3F);
        }
    }

    public int To
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get
        {
            return (int)((data >> 6) & 0x3F);
        }
    }

    public int PromotionPiece
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get
        {
            return (int)((data >> 12) & 7);
        }
    }

    public int MovingPiece
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get
        {
            return (int)((data >> 15) & 7);
        }
    }

    public int CapturedPiece
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get
        {
            return (int)((data >> 18) & 7);
        }
    }

    public int Flag
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get
        {
            return (int)((data >> 21) & 7);
        }
    }

    public bool IsCapture
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get
        {
            return CapturedPiece != Piece.None;
        }
    }

    public bool IsPromotion
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get
        {
            return PromotionPiece != Piece.None;
        }
    }

    // from + to + promoted: enough to identify the move (for the transposition table)
    public int Key
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get
        {
            return (int)(data & 0x7FFF);
        }
    }

    // UCI notation: "e2e4", "e7e8q", "e1g1"
    public string ToUci()
    {
        if (this == None)
        {
            return "0000";
        }

        string uci = Square.ToName(From) + Square.ToName(To);
        if (IsPromotion)
        {
            uci += Piece.ToFenChar(Color.Black, PromotionPiece);
        }

        return uci;
    }

    public override string ToString()
    {
        return ToUci();
    }

    public static bool operator ==(Move a, Move b)
    {
        return a.data == b.data;
    }

    public static bool operator !=(Move a, Move b)
    {
        return a.data != b.data;
    }

    public override bool Equals(object? obj)
    {
        return obj is Move other && other.data == data;
    }

    public override int GetHashCode()
    {
        return (int)data;
    }
}
