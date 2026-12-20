using System.Diagnostics;

namespace Ynode.Claude;

// "bench [depth]": searches a fixed set of positions to a fixed depth and prints the total node count.
// A change that must not alter the search (refactoring, speed-up) must give the same node count;
// a change that does alter it writes the new count into its commit message ("Bench: 1234567").
public static class Bench
{
    public const int DefaultDepth = 5;

    private static readonly string[] Positions =
    [
        Pos.StartFen,
        "r3k2r/p1ppqpb1/bn2pnp1/3PN3/1p2P3/2N2Q1p/PPPBBPPP/R3K2R w KQkq - 0 1",
        "8/2p5/3p4/KP5r/1R3p1k/8/4P1P1/8 w - - 0 1",
        "r3k2r/Pppp1ppp/1b3nbN/nP6/BBP1P3/q4N2/Pp1P2PP/R2Q1RK1 w kq - 0 1",
        "rnbq1k1r/pp1Pbppp/2p5/8/2B5/8/PPP1NnPP/RNBQK2R w KQ - 1 8",
        "r4rk1/1pp1qppp/p1np1n2/2b1p1B1/2B1P1b1/P1NP1N2/1PP1QPPP/R4RK1 w - - 0 10",
        "rnbqkb1r/pp1p1ppp/4pn2/2pP4/2P5/2N5/PP2PPPP/R1BQKBNR b KQkq - 0 4",
        "6k1/5ppp/8/8/8/8/5PPP/3R2K1 w - - 0 1",
    ];

    // Runs on the search thread (deep recursion needs its large stack).
    // 'searcher' should be a silent one: the per-iteration info lines are not wanted here.
    // The table is cleared before each position, so the node counts do not depend on what ran before.
    public static void Run(Searcher searcher, TTable ttable, int depth, Action<string> output)
    {
        var limits = new SearchLimits { Depth = depth };
        long totalNodes = 0;
        var watch = Stopwatch.StartNew();

        for (int i = 0; i < Positions.Length; i++)
        {
            var pos = new Pos(Positions[i]);
            ttable.Clear();
            searcher.ClearHistory();
            searcher.StopRequested = false;
            Move best = searcher.Think(ref pos, in limits, [pos.HashKey]);   // no game history
            totalNodes += searcher.Nodes;
            output($"Position {i + 1,2}/{Positions.Length}: {searcher.Nodes,10} nodes  bestmove {best.ToUci()}");
        }

        watch.Stop();
        long ms = Math.Max(watch.ElapsedMilliseconds, 1);
        output($"Depth: {depth}");
        output($"Time:  {ms} ms");
        output($"Nodes: {totalNodes}");
        output($"NPS:   {totalNodes * 1000 / ms}");
    }
}
