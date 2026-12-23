using System.Runtime.CompilerServices;

namespace Ynode.Claude;

// Continuation history: [previous piece][previous to][piece][to], pieces with color.
// How well a quiet move worked as an answer to a move played one ply earlier (the opponent's last move)
// or two plies earlier (our own last move). One table serves both.
// A quiet move that caused a beta cutoff gets a bonus, the quiet moves searched before it a penalty.
// When there is no previous move (root, null move) the score is 0 and updates are skipped.
// Part of History; one instance per Searcher.
public sealed class ContinuationHistory
{
    // Scores stay within [-Max, Max] (gravity, as in QuietHistory); they fit in a short
    public const int Max = QuietHistory.Max;

    // One block of [piece][to] per [previous piece][previous to]
    private const int BlockSize = Piece.ColoredCount * Square.Count;

    private readonly short[] scores = new short[BlockSize * BlockSize];   // 12 * 64 * 12 * 64, about 1.2 MB

    // 'previousColor': the side that played 'previousMove'; 'color': the side that plays 'move'
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int GetScore(int previousColor, Move previousMove, int color, Move move)
    {
        if (previousMove == Move.None)
        {
            return 0;
        }

        return scores[Index(previousColor, previousMove, color, move)];
    }

    public void AddBonus(int previousColor, Move previousMove, int color, Move move, int amount)
    {
        Update(previousColor, previousMove, color, move, amount);
    }

    public void AddPenalty(int previousColor, Move previousMove, int color, Move move, int amount)
    {
        Update(previousColor, previousMove, color, move, -amount);
    }

    public void Clear()
    {
        Array.Clear(scores);
    }

    // Gravity: score += change - score * |change| / Max, never leaves [-Max, Max]
    private void Update(int previousColor, Move previousMove, int color, Move move, int change)
    {
        if (previousMove == Move.None)
        {
            return;
        }

        ref short entry = ref scores[Index(previousColor, previousMove, color, move)];
        int score = entry;
        score += change - score * Math.Abs(change) / Max;
        entry = (short)score;
    }

    // [previous piece][previous to][piece][to]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Index(int previousColor, Move previousMove, int color, Move move)
    {
        int previousPiece = Piece.WithColor(previousColor, previousMove.MovingPiece);
        int piece = Piece.WithColor(color, move.MovingPiece);
        return (previousPiece * Square.Count + previousMove.To) * BlockSize + piece * Square.Count + move.To;
    }
}
