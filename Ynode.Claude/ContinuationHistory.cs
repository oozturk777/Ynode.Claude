using System.Runtime.CompilerServices;

namespace Ynode.Claude;

// Continuation history: [previous piece][previous to][piece][to].
// How well a quiet move worked as an answer to a move played one ply earlier (the opponent's last move)
// or two plies earlier (our own last move). One table serves both.
// A quiet move that caused a beta cutoff gets a bonus, the quiet moves searched before it a penalty.
// Pieces are colored (Piece.WithColor). Part of History; one instance per Searcher.
public sealed class ContinuationHistory
{
    // Scores stay within [-Max, Max] (gravity, as in QuietHistory); they fit in a short
    public const int Max = QuietHistory.Max;

    // One block of [piece][to] per [previous piece][previous to]
    private const int BlockSize = Piece.ColoredCount * Square.Count;

    private readonly short[] scores = new short[BlockSize * BlockSize];   // 12 * 64 * 12 * 64, about 1.2 MB

    // The block of one earlier move; ContinuationKey.None if there is no such move
    // (root, null move): then every score is 0 and updates are skipped
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ContinuationKey Key(Move previousMove, int previousPiece)
    {
        return previousMove == Move.None
             ? ContinuationKey.None
             : new ContinuationKey((previousPiece * Square.Count + previousMove.To) * BlockSize);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int GetScore(ContinuationKey key, int piece, Move move)
    {
        return key.IsNone ? 0 : scores[key.Offset + piece * Square.Count + move.To];
    }

    public void AddBonus(ContinuationKey key, int piece, Move move, int amount)
    {
        Update(key, piece, move, amount);
    }

    public void AddPenalty(ContinuationKey key, int piece, Move move, int amount)
    {
        Update(key, piece, move, -amount);
    }

    public void Clear()
    {
        Array.Clear(scores);
    }

    // Gravity: score += change - score * |change| / Max, never leaves [-Max, Max]
    private void Update(ContinuationKey key, int piece, Move move, int change)
    {
        if (key.IsNone)
        {
            return;
        }

        ref short entry = ref scores[key.Offset + piece * Square.Count + move.To];
        int score = entry;
        score += change - score * Math.Abs(change) / Max;
        entry = (short)score;
    }
}

// Where the [piece][to] block of one earlier move starts in the continuation history table
public readonly struct ContinuationKey
{
    public static readonly ContinuationKey None = new ContinuationKey(-1);

    public readonly int Offset;

    public ContinuationKey(int offset)
    {
        Offset = offset;
    }

    public bool IsNone => Offset < 0;
}
