namespace Ynode.Claude;

// Move ordering knowledge learned during the search. Each kind lives in its own class;
// History holds them together and updates all of them when a move causes a beta cutoff.
// One instance per Searcher (with more threads, each thread has its own).
public sealed class History
{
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

    // A quiet move caused a beta cutoff: every table learns it here
    // (deeper cutoffs count more in the history)
    public void UpdateQuietCutoff(Move move, int color, int depth, int ply)
    {
        Killers.Add(ply, move);
        Quiet.AddScore(color, move, depth * depth);
    }
}
