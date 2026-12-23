namespace Ynode.Claude;

// Move ordering knowledge learned during the search. Each kind lives in its own class;
// History holds them together and updates all of them when a move causes a beta cutoff.
// One instance per Searcher (with more threads, each thread has its own).
public sealed class History
{
    // Bonus / penalty for a cutoff at this depth: grows with depth, capped
    // (deep cutoffs count more, but one cutoff must not overrule everything learned)
    private const int BonusCap = 1200;

    public readonly Killers Killers = new Killers();
    public readonly QuietHistory Quiet = new QuietHistory();

    // New game (ucinewgame, each bench position): forget everything
    public void Clear()
    {
        Killers.ClearAll();
        Quiet.Clear();
    }

    // New search (go): killers belong to the old root's plies; history is kept but weighs less
    public void NewSearch()
    {
        Killers.ClearAll();
        Quiet.Halve();
    }

    // A quiet move caused a beta cutoff: every table learns it here.
    // 'quietsTried': the quiet moves searched before it in this node; they did not cut, so they get a penalty.
    public void UpdateQuietCutoff(Move move, int color, int depth, int ply, ref MoveList quietsTried)
    {
        Killers.Add(ply, move);

        int amount = Bonus(depth);
        Quiet.AddBonus(color, move, amount);
        for (int i = 0; i < quietsTried.Count; i++)
        {
            Quiet.AddPenalty(color, quietsTried[i], amount);
        }
    }

    private static int Bonus(int depth)
    {
        return Math.Min(16 * depth * depth + 32 * depth + 16, BonusCap);
    }
}
