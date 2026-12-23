namespace Ynode.Claude;

// Late move reductions: with good move ordering, a quiet move that comes late is rarely the best.
// It is searched shallower with a zero window first; only if it beats alpha is it searched again at full depth.
// The table never changes after it is filled, so it is static and can be shared by all threads.
public static class LMR
{
    public const int MinDepth = 3;          // no reductions in shallow nodes
    public const int MinMovesNonPv = 3;     // legal moves searched at full depth before any reduction
    public const int MinMovesPv = 4;        // one more in PV nodes

    private const int TableSize = 64;       // depth and move number are capped at 63
    private static readonly int[] lmrTable = BuildTable();

    // Plies to take off the normal depth - 1 for the 'moveNumber'-th legal move (1 = first).
    // Grows slowly with both depth and move number; one less in PV nodes; never negative.
    public static int Reduction(int depth, int moveNumber, bool pvNode)
    {
        int d = Math.Min(depth, TableSize - 1);
        int m = Math.Min(moveNumber, TableSize - 1);
        int r = lmrTable[d * TableSize + m];
        if (pvNode)
        {
            r--;
        }

        return Math.Max(r, 0);
    }

    // A capture or promotion that loses material (SEE < 0): half the table value, at least one ply.
    // Less than for a quiet move: SEE only sees the exchange on one square, not the lines it opens.
    public static int BadNoisyReduction(int depth, int moveNumber, bool pvNode)
    {
        return Math.Max(Reduction(depth, moveNumber, pvNode) / 2, 1);
    }

    // History: a quiet move that often cut before is reduced less, one that rarely did is reduced more.
    // The quiet move score is the sum of three tables (from-to + two continuation histories), each
    // within ±QuietHistory.Max; one ply per half of one table's range. A move with no history (score
    // about 0) keeps the table reduction. The caller keeps the result between 0 and depth - 2.
    private const int HistoryDivisor = QuietHistory.Max / 2;

    public static int HistoryAdjustment(int historyScore)
    {
        return historyScore / HistoryDivisor;
    }

    // 0.75 + ln(depth) * ln(moveNumber) / 2.25 (rounded down)
    private static int[] BuildTable()
    {
        var t = new int[TableSize * TableSize];
        for (int d = 1; d < TableSize; d++)
        {
            for (int m = 1; m < TableSize; m++)
            {
                t[d * TableSize + m] = (int)(0.75 + Math.Log(d) * Math.Log(m) / 2.25);
            }
        }
        return t;
    }
}
