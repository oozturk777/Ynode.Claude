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
    public readonly CounterMoves CounterMoves = new CounterMoves();
    public readonly ContinuationHistory Continuation = new ContinuationHistory();
    public readonly CaptureHistory Capture = new CaptureHistory();

    // New game (ucinewgame, each bench position): forget everything
    public void Clear()
    {
        Killers.ClearAll();
        Quiet.Clear();
        CounterMoves.Clear();
        Continuation.Clear();
        Capture.Clear();
    }

    // New search (go): killers belong to the old root's plies; history is kept but weighs less
    // (counter moves and continuation history are kept: they do not depend on the root)
    public void NewSearch()
    {
        Killers.ClearAll();
        Quiet.Halve();
        Capture.Halve();
    }

    // Ordering score of a quiet move of 'color': from-to history plus how well it answered
    // the move one ply earlier (previous1, played by the opponent) and two plies earlier (previous2, our own)
    public int QuietScore(int color, Move move, Move previous1, Move previous2)
    {
        int them = color ^ 1;
        return Quiet.GetScore(color, move)
             + Continuation.GetScore(them, previous1, color, move)
             + Continuation.GetScore(color, previous2, color, move);
    }

    // A quiet move of 'color' caused a beta cutoff: every table learns it here.
    // 'quietsTried' / 'capturesTried': the quiet moves and captures searched before it in this node;
    // they did not cut, so they get a penalty.
    // 'previous1': the opponent's move into this node, 'previous2': our move before it
    // (Move.None after a null move or before the root).
    public void UpdateQuietCutoff(Move move, int color, int depth, int ply, ref MoveList quietsTried,
                                  ref MoveList capturesTried, Move previous1, Move previous2)
    {
        int them = color ^ 1;

        Killers.Add(ply, move);
        CounterMoves.SetMove(them, previous1, move);

        int amount = Bonus(depth);

        Quiet.AddBonus(color, move, amount);
        Continuation.AddBonus(them, previous1, color, move, amount);
        Continuation.AddBonus(color, previous2, color, move, amount);

        for (int i = 0; i < quietsTried.Count; i++)
        {
            Move tried = quietsTried[i];
            Quiet.AddPenalty(color, tried, amount);
            Continuation.AddPenalty(them, previous1, color, tried, amount);
            Continuation.AddPenalty(color, previous2, color, tried, amount);
        }

        PenalizeCaptures(color, amount, ref capturesTried);
    }

    // A capture of 'color' caused a beta cutoff: bonus for it, penalty for the captures searched before it
    public void UpdateCaptureCutoff(Move move, int color, int depth, ref MoveList capturesTried)
    {
        int amount = Bonus(depth);
        Capture.AddBonus(color, move, amount);
        PenalizeCaptures(color, amount, ref capturesTried);
    }

    private void PenalizeCaptures(int color, int amount, ref MoveList capturesTried)
    {
        for (int i = 0; i < capturesTried.Count; i++)
        {
            Capture.AddPenalty(color, capturesTried[i], amount);
        }
    }

    private static int Bonus(int depth)
    {
        return Math.Min(16 * depth * depth + 32 * depth + 16, BonusCap);
    }
}
