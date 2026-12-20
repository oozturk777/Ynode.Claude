namespace Ynode.Claude;

// State that MakeMove cannot rebuild when the move is taken back.
// MakeMove fills it (out), the caller keeps it as a local, UnmakeMove reads it (in).
// The captured piece is not here: it is stored in the Move itself.
public readonly struct UndoInfo
{
    public int CastlingRights { get; }
    public int EPSquare { get; }
    public int FiftyMoveCnt { get; }
    public ulong HashKey { get; }

    public UndoInfo(int castlingRights, int epSquare, int fiftyMoveCnt, ulong hashKey)
    {
        CastlingRights = castlingRights;
        EPSquare = epSquare;
        FiftyMoveCnt = fiftyMoveCnt;
        HashKey = hashKey;
    }
}
