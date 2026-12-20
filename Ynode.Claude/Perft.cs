namespace Ynode.Claude;

// Perft: counts the leaf nodes of the legal move tree to a fixed depth.
// Known counts for standard positions check move generation and make/unmake together.
public static class Perft
{
    public static long Count(ref Pos pos, int depth)
    {
        if (depth == 0)
        {
            return 1;
        }

        var moves = new MoveList();
        MoveGen.GenerateAll(in pos, ref moves);

        long nodes = 0;
        for (int i = 0; i < moves.Count; i++)
        {
            Move move = moves[i];
            pos.MakeMove(move, out UndoInfo undo);
            if (!pos.InCheck(pos.SideToMove ^ 1))   // skip moves that leave the own king in check
            {
                nodes += Count(ref pos, depth - 1);
            }
            pos.UnmakeMove(move, in undo);
        }
        return nodes;
    }

    // Prints the node count below each root move, then the total.
    // Compare with another engine's "divide" output to find a wrong move.
    public static long Divide(ref Pos pos, int depth)
    {
        var moves = new MoveList();
        MoveGen.GenerateAll(in pos, ref moves);

        long total = 0;
        for (int i = 0; i < moves.Count; i++)
        {
            Move move = moves[i];
            pos.MakeMove(move, out UndoInfo undo);
            if (!pos.InCheck(pos.SideToMove ^ 1))
            {
                long nodes = Count(ref pos, depth - 1);
                Console.WriteLine($"{move.ToUci()}: {nodes}");
                total += nodes;
            }
            pos.UnmakeMove(move, in undo);
        }
        Console.WriteLine();
        Console.WriteLine($"Nodes: {total}");
        return total;
    }
}
