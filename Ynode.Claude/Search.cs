using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace Ynode.Claude;

// Limits from the UCI "go" command. 0 means "not given".
public struct SearchLimits
{
    public int Depth;       // go depth <n>
    public int MoveTime;    // go movetime <ms>
    public int WhiteTime;   // go wtime <ms>
    public int BlackTime;   // go btime <ms>
    public int WhiteInc;    // go winc <ms>
    public int BlackInc;    // go binc <ms>
    public int MovesToGo;   // go movestogo <n>
    public bool Infinite;   // go infinite (also a bare "go")
    public bool HasClock;   // wtime or btime was given (then 0 or less means: no time left, not "not given")
    public long Nodes;      // go nodes <n> (soft: no new iteration after n nodes; hard stop at NodeHardFactor * n)
}

// Iterative deepening + alpha-beta (negamax) + quiescence.
// One Searcher per engine; Think() runs on the search thread.
public sealed class Searcher
{
    public const int MaxPly = 128;
    public const int Infinity = 32001;
    public const int Mate = 32000;                  // score of "mated right now" is -Mate
    public const int MateBound = Mate - MaxPly;     // |score| >= MateBound means a forced mate

    // Milliseconds kept back from every move for GUI / OS delays (UCI option MoveOverhead)
    public const int DefaultMoveOverhead = 100;
    public const int MinMoveOverhead = 0;
    public const int MaxMoveOverhead = 5000;

    // Soft limit scaling (percent): best move changed in the last iteration / stable for
    // StableIterations or more; extra when the score fell by more than ScoreDropMargin
    private const int UnstablePercent = 140;
    private const int StablePercent = 70;
    private const int StableIterations = 3;
    private const int ScoreDropMargin = 30;
    private const int ScoreDropPercent = 130;
    private const int DefaultMovesToGo = 30;        // guess when the GUI gives no movestogo
    private const int TimeCheckMask = 2048 - 1;     // look at the clock every 2048 nodes

    // Null move pruning
    private const int NullMoveMinDepth = 3;         // not in shallow nodes
    // R: the pass is searched to depth - 1 - R, with
    // R = NullMoveReduction + depth / NullMoveDepthDivisor + min((staticEval - beta) / NullMoveEvalDivisor, NullMoveEvalMax)
    private const int NullMoveReduction = 3;
    private const int NullMoveDepthDivisor = 4;     // one ply more per 4 plies of depth
    private const int NullMoveEvalDivisor = 200;    // one ply more per 200 cp above beta ...
    private const int NullMoveEvalMax = 2;          // ... at most two

    // Reverse futility pruning: in a shallow node far above beta, return without searching
    private const int RfpMaxDepth = 6;
    private const int RfpMargin = 80;               // centipawns per ply of depth left

    // Futility pruning: in a shallow node so far below alpha that a quiet move cannot help, skip quiet moves
    private const int FutilityMaxDepth = 3;
    private const int FutilityBase = 100;           // margin = FutilityBase + FutilityMargin * depth
    private const int FutilityMargin = 100;

    // Late move pruning: in a shallow node only the first LmpBase + depth * depth quiet moves are searched
    private const int LmpMaxDepth = 3;
    private const int LmpBase = 3;

    // SEE pruning: in a shallow node skip moves that lose too much material on their target square
    private const int SeeMaxDepth = 8;
    private const int SeeQuietMargin = 100;         // quiet moves: skipped if SEE < -SeeQuietMargin * depth
    private const int SeeNoisyMargin = 20;          // captures: skipped if SEE < -SeeNoisyMargin * depth * depth

    // Quiescence results are stored in the TT with this depth: below every main search result
    private const int QuiescenceDepth = 0;

    // Aspiration windows: from this depth each iteration starts with a narrow window around the last score
    private const int AspirationMinDepth = 4;
    private const int AspirationWindow = 25;        // half width in centipawns; doubled after each fail
    private const int AspirationMaxWindow = 1000;   // wider than this: search with the full window

    private readonly Action<string> output;
    private readonly Stopwatch clock = new Stopwatch();

    // PV of the last completed iteration: its moves are tried first in the next one
    private PvPath previousPv;

    // Positions of the game and of the current search path, for repetition detection
    private readonly RepetitionHistory repetitions = new RepetitionHistory();

    // Transposition table: owned by Engine, shared by all searchers
    private readonly TTable ttable;

    // Killers, quiet history, counter moves: move ordering learned during the search
    private readonly History history = new History();

    // What happened on the current search path, one item per ply
    private struct SearchStackItem
    {
        public Move Move;      // the move played from this ply (Move.None: null move, or not played yet);
                               // it holds the moving piece, the color follows from the ply
        public int StaticEval; // static evaluation of this ply's position (NoStaticEval: in check, or before the root)
    }

    private const int NoStaticEval = -Infinity;

    // Items before the root (ply -1, -2) exist so that every node can look back two plies.
    // Always accessed by ref (Item(ply)): a copy would lose what is written to it.
    private const int SearchStackOffset = 2;
    private readonly SearchStackItem[] searchStack = new SearchStackItem[MaxPly + SearchStackOffset];

    private volatile bool stop;
    private long nodes;
    private long softLimitMs;   // do not start a new iteration after this
    private long hardLimitMs;   // abort the running iteration after this
    private bool clockManaged;  // the limits come from the clock (wtime / btime), not from movetime or depth

    // Set by the UCI option between searches
    public int MoveOverhead { get; set; } = DefaultMoveOverhead;

    // Node limit ("go nodes", datagen): an iteration that started before the soft limit may run
    // up to NodeHardFactor times the limit
    private const int NodeHardFactor = 4;
    private long hardNodeLimit = long.MaxValue;

    // Score of the last finished iteration, from the side to move's point of view (datagen)
    public int LastScore { get; private set; }

    // Contempt (datagen): a draw by repetition or the fifty-move rule is worth -Contempt for the side
    // that searches (the root's side to move) and +Contempt for its opponent, so the searching side
    // avoids draws. 0 in normal play.
    public int Contempt { get; set; }

    // Even plies: the root's side to move; odd plies: its opponent
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int DrawScore(int ply)
    {
        return (ply & 1) == 0 ? -Contempt : Contempt;
    }

    public Searcher(Action<string> output, TTable ttable)
    {
        this.output = output;
        this.ttable = ttable;
    }

    // Set by Engine: true asks the running search to return as soon as possible
    public bool StopRequested
    {
        get { return stop; }
        set { stop = value; }
    }

    // Nodes searched by the last Think call (used by bench)
    public long Nodes => nodes;

    // New game: what was learned about move order in the old game does not apply
    public void ClearHistory()
    {
        history.Clear();
    }

    // Searches 'pos' within 'limits' and returns the best move (Move.None if there is no legal move).
    // 'pos' is changed during the search but is the same position again when Think returns.
    // 'gameKeys': hash keys of the game so far, ending with 'pos' (for repetition detection).
    public Move Think(ref Pos pos, in SearchLimits limits, IReadOnlyList<ulong> gameKeys)
    {
        clock.Restart();
        nodes = 0;
        previousPv.Clear();
        repetitions.SetGame(gameKeys);
        history.NewSearch();
        Array.Clear(searchStack);
        Item(-1).StaticEval = NoStaticEval;
        Item(-2).StaticEval = NoStaticEval;
        SetTimeLimits(pos.SideToMove, in limits);
        hardNodeLimit = limits.Nodes > 0 ? limits.Nodes * NodeHardFactor : long.MaxValue;
        LastScore = 0;

        // Fallback if even depth 1 is stopped: any legal move
        Move bestMove = FirstLegalMove(ref pos);
        if (bestMove == Move.None)
        {
            return Move.None;
        }

        int maxDepth = limits.Depth > 0 ? Math.Min(limits.Depth, MaxPly - 1) : MaxPly - 1;
        var rootPv = new PvPath();
        int score = 0;

        // Time management: how many iterations in a row the best move stayed the same,
        // and the previous iteration's score
        int stableIterations = 0;
        int previousScore = 0;

        for (int depth = 1; depth <= maxDepth; depth++)
        {
            score = AspirationSearch(ref pos, depth, score, ref rootPv, out Move partialBest);
            if (stop)
            {
                // Unfinished iteration. The previous best move is searched first, so a root move
                // that was searched to the end and beat it is better information than the
                // previous iteration's choice. Otherwise keep the previous result.
                if (partialBest != Move.None)
                {
                    bestMove = partialBest;
                }

                break;
            }

            stableIterations = depth > 1 && rootPv[0] == bestMove ? stableIterations + 1 : 0;
            int scoreDrop = depth > 1 ? previousScore - score : 0;
            previousScore = score;

            bestMove = rootPv[0];
            previousPv = rootPv;
            LastScore = score;
            PrintInfo(depth, score);

            if (limits.Nodes > 0 && nodes >= limits.Nodes)
            {
                break;   // node limit reached
            }

            if (clock.ElapsedMilliseconds >= AdjustedSoftLimit(stableIterations, scoreDrop))
            {
                break;   // the next iteration would most likely not finish in time
            }
        }

        // UCI: after "go infinite" bestmove may only be sent once the GUI says "stop"
        while (limits.Infinite && !stop)
        {
            Thread.Sleep(1);
        }

        return bestMove;
    }

    // One iteration of iterative deepening. The score rarely moves far from the last iteration's,
    // so the root is searched with a narrow window around it: more cutoffs, fewer nodes.
    // If the result falls outside the window it is only a bound: widen that side and search again.
    // Only a result inside the window is exact and comes with a full PV.
    // 'partialBest': if the search is stopped, the best root move this iteration proved
    // (searched to the end and better than the moves before it, or failed high), else Move.None.
    private int AspirationSearch(ref Pos pos, int depth, int lastScore, ref PvPath rootPv, out Move partialBest)
    {
        partialBest = Move.None;
        int window = AspirationWindow;
        int alpha = -Infinity;
        int beta = Infinity;

        // Not in the first iterations (the score is still unstable) and not around mate scores
        if (depth >= AspirationMinDepth && Math.Abs(lastScore) < MateBound)
        {
            alpha = Math.Max(lastScore - window, -Infinity);
            beta = Math.Min(lastScore + window, Infinity);
        }

        while (true)
        {
            int score = Search(ref pos, depth, 0, alpha, beta, ref rootPv, true);
            if (stop)
            {
                // A stopped root keeps in rootPv only moves whose search finished and raised alpha
                if (rootPv.Length > 0)
                {
                    partialBest = rootPv[0];
                }

                return score;
            }

            if (score > alpha && score < beta)
            {
                return score;   // inside the window: exact
            }

            // Fail high: that move is at least as good as beta, keep it in case the re-search is stopped.
            // Fail low: no move is proven better than before.
            partialBest = score >= beta && rootPv.Length > 0 ? rootPv[0] : Move.None;

            window *= 2;
            if (window > AspirationMaxWindow)
            {
                alpha = -Infinity;   // the score jumps a lot: give up the window
                beta = Infinity;
            }
            else
            if (score <= alpha)
            {
                alpha = Math.Max(score - window, -Infinity);   // fail low: the position is worse than expected
            }
            else
            {
                beta = Math.Min(score + window, Infinity);     // fail high: better than expected
            }
        }
    }

    // Alpha-beta in negamax form (fail-soft). Score is from the side to move's point of view.
    // 'pv' receives the best line from this position (empty if no move raised alpha).
    // 'allowNull': false right after a null move (no two passes in a row).
    private int Search(ref Pos pos, int depth, int ply, int alpha, int beta, ref PvPath pv, bool allowNull)
    {
        pv.Clear();

        // A position seen before on the way here: the side that wants a draw can repeat it again.
        // Not at the root: there a move must be chosen.
        repetitions.Set(ply, pos.HashKey);
        if (ply > 0 && repetitions.IsRepetition(ply, pos.FiftyMoveCnt))
        {
            return DrawScore(ply);
        }

        bool inCheck = pos.InCheck(pos.SideToMove);
        if (inCheck)
        {
            depth++;   // check extension: never drop into quiescence while in check
        }

        if (depth <= 0)
        {
            return Quiescence(ref pos, ply, alpha, beta, ref pv);
        }

        if (CheckStop())
        {
            return 0;
        }

        if (ply > 0 && pos.FiftyMoveCnt >= 100)
        {
            return DrawScore(ply);   // fifty-move rule (100 half moves)
        }

        if (ply >= MaxPly - 1)
        {
            return Eval.Evaluate(in pos);
        }

        // Transposition table: a deep enough result of this position can end the search here
        // (not at the root: there a move and a PV are needed)
        bool ttHit = ttable.LookUp(pos.HashKey, out TTData tt);
        int ttMoveKey = ttHit ? tt.MoveKey : 0;

        if (ttHit && ply > 0 && tt.Depth >= depth)
        {
            int ttScore = ScoreFromTT(tt.Score, ply);
            if (tt.Bound == Bound.Exact
                || (tt.Bound == Bound.Lower && ttScore >= beta)
                || (tt.Bound == Bound.Upper && ttScore <= alpha))
            {
                return ttScore;
            }
        }

        // The children of this node start without killers: killers left in ply + 1 come from
        // another part of the tree and are less likely to fit here.
        // ply + 1 <= MaxPly - 1: deeper nodes returned above.
        history.Killers.Clear(ply + 1);

        var childPv = new PvPath();
        bool pvNode = beta - alpha > 1;   // a full window: this node can be on the PV

        // Static evaluation, for the pruning decisions below (not used in check: there is no "stand still")
        int staticEval = inCheck ? NoStaticEval : Eval.Evaluate(in pos);
        Item(ply).StaticEval = staticEval;

        // Improving: our static evaluation is better than at our previous turn (two plies back).
        // Then a cutoff is more likely and the moves here more promising: prune less, reduce less.
        // If there is nothing to compare with (in check then, or before the root), it counts as improving.
        bool improving = !inCheck && staticEval > Item(ply - 2).StaticEval;

        // Reverse futility pruning: shallow, not on the PV, and even after giving away
        // a margin per ply of depth left we are still above beta: the opponent will avoid
        // this position anyway, so return without searching. One ply less margin when improving.
        // Not around mate scores (the margin means nothing there).
        if (!pvNode && ply > 0 && !inCheck && depth <= RfpMaxDepth
            && Math.Abs(beta) < MateBound
            && staticEval - RfpMargin * (depth - (improving ? 1 : 0)) >= beta)
        {
            return staticEval;
        }

        // Null move pruning: if we pass and a reduced search still reaches beta,
        // a real move will do at least as well: cut this node.
        // Not in check (passing would be illegal), not with only pawns or a single minor piece (zugzwang),
        // not when we are already below beta, never twice in a row.
        if (allowNull && ply > 0 && !inCheck && depth >= NullMoveMinDepth
            && pos.HasNullMoveMaterial(pos.SideToMove)
            && staticEval >= beta)
        {
            Item(ply).Move = Move.None;   // the child has no previous move to answer
            pos.MakeNullMove(out UnmakeInfo nullUndo);
            // Deeper nodes and positions far above beta can afford a shallower check
            int r = NullMoveReduction + depth / NullMoveDepthDivisor
                    + Math.Min((staticEval - beta) / NullMoveEvalDivisor, NullMoveEvalMax);
            int nullScore = -Search(ref pos, depth - 1 - r, ply + 1, -beta, -beta + 1, ref childPv, false);
            pos.UnmakeNullMove(in nullUndo);

            if (stop)
            {
                return 0;
            }

            if (nullScore >= beta)
            {
                return nullScore >= MateBound ? beta : nullScore;   // a mate found after a pass is not real
            }
        }

        // The TT move is rebuilt from its key and checked: a wrong or foreign key gives Move.None
        Move ttMove = ttMoveKey != 0 ? MoveGen.MoveFromKey(in pos, ttMoveKey) : Move.None;
        bool ttCapture = ttMove != Move.None && ttMove.IsCapture;
        Move killer1 = history.Killers.First(ply);
        Move killer2 = history.Killers.Second(ply);

        int us = pos.SideToMove;

        // previous1: the opponent's move into this node; previous2: our move before it
        // (Move.None after a null move or before the root)
        Move previous1 = Item(ply - 1).Move;
        Move previous2 = Item(ply - 2).Move;

        // The quiet move that last refuted the opponent's move
        Move counterMove = history.CounterMoves.GetMove(us ^ 1, previous1);

        var picker = new MovePicker(ttMove, PvMoveAt(ply), killer1, killer2, counterMove, history,
                                    previous1, previous2, noisyOnly: false);

        int bestScore = -Infinity;
        Move bestMove = Move.None;   // the move that raised alpha, if any
        int legalMoves = 0;
        Move move;

        // Futility: shallow, not on the PV, not in check, and even a generous margin on top of
        // the static evaluation does not reach alpha: a quiet move will not change that.
        // Not around mate scores.
        bool futile = !pvNode && !inCheck && depth <= FutilityMaxDepth
                      && Math.Abs(alpha) < MateBound
                      && staticEval + FutilityBase + FutilityMargin * depth <= alpha;

        // Late move pruning: the move order is good enough that a late quiet move in a shallow
        // node is very unlikely to be the best one. Half as many when not improving.
        bool lmpNode = !pvNode && !inCheck && depth <= LmpMaxDepth;
        int lmpLimit = improving ? LmpBase + depth * depth : (LmpBase + depth * depth) / 2;
        int quietMoves = 0;

        // Quiet moves and captures searched without a cutoff: they get a history penalty if a later move cuts
        var quietsTried = new MoveList();
        var capturesTried = new MoveList();

        // SEE pruning: shallow, not the root, not in check
        bool seeNode = ply > 0 && !inCheck && depth <= SeeMaxDepth;

        while ((move = picker.Next(in pos)) != Move.None)
        {
            bool quiet = !move.IsCapture && !move.IsPromotion;

            // SEE pruning, decided here (SEE needs the position before the move) and applied after
            // MakeMove, where it is known whether the move gives check. Never the first move, and
            // only once a searched move has a score that is not a forced loss.
            bool seePrune = false;
            if (seeNode && legalMoves > 0 && bestScore > -MateBound && !SEE.TakesEqualOrMore(move))
            {
                int threshold = quiet ? -SeeQuietMargin * depth : -SeeNoisyMargin * depth * depth;
                int see = picker.SeeKnown ? picker.LastSee : SEE.Evaluate(in pos, move);
                seePrune = see < threshold;
            }

            if (!pos.MakeMove(move, out UnmakeInfo undo))
            {
                continue;   // illegal: own king left in check (already taken back)
            }

            legalMoves++;

            bool givesCheck = pos.InCheck(pos.SideToMove);

            if (seePrune && !givesCheck)
            {
                pos.UnmakeMove(move, in undo);
                continue;
            }

            // Futility pruning: skip quiet moves that do not give check (never the first move:
            // a searched move gives the node a real score)
            if (futile && legalMoves > 1 && quiet && !givesCheck)
            {
                pos.UnmakeMove(move, in undo);
                continue;
            }

            // Late move pruning: skip quiet moves (not giving check) after the first few
            if (quiet)
            {
                quietMoves++;
                if (lmpNode && quietMoves > lmpLimit && legalMoves > 1 && !givesCheck)
                {
                    pos.UnmakeMove(move, in undo);
                    continue;
                }
            }

            // The child sees which move led to it
            Item(ply).Move = move;

            int newDepth = depth - 1;
            int score;

            // Late move reductions: a late move that does not give check, quiet or losing material
            int reduction = 0;
            bool lateMove = depth >= LMR.MinDepth
                            && legalMoves > (pvNode ? LMR.MinMovesPv : LMR.MinMovesNonPv)
                            && !inCheck && !givesCheck;

            if (lateMove)
            {
                if (quiet)
                {
                    // One ply more when not improving; less for a good history score, more for a bad one;
                    // one ply less for a killer or counter move (it cut elsewhere); one ply more when the
                    // TT move is a capture (the best move here is likely not a quiet one).
                    int historyScore = history.QuietScore(us, move, previous1, previous2);
                    bool refutation = move == killer1 || move == killer2 || move == counterMove;
                    reduction = LMR.Reduction(depth, legalMoves, pvNode)
                                + (improving ? 0 : 1)
                                - LMR.HistoryAdjustment(historyScore)
                                - (refutation ? 1 : 0)
                                + (ttCapture ? 1 : 0);
                }
                else
                if (picker.IsBadNoisy)
                {
                    // A late capture or promotion that loses material
                    reduction = LMR.BadNoisyReduction(depth, legalMoves, pvNode);
                }

                // Never an extension, at least depth 1 left (depth >= LMR.MinDepth: the upper bound is at least 1)
                reduction = Math.Clamp(reduction, 0, newDepth - 1);
            }

            // Principal variation search: the first move gets the full window. Every later move is
            // expected to be worse, so it only has to prove "not better than alpha" with a zero window
            // (cheaper: many more cutoffs). If it is better after all, it is searched again.
            if (legalMoves == 1)
            {
                score = -Search(ref pos, newDepth, ply + 1, -beta, -alpha, ref childPv, true);
            }
            else
            {
                // Zero window, reduced if LMR applies
                score = -Search(ref pos, newDepth - reduction, ply + 1, -alpha - 1, -alpha, ref childPv, true);

                // A reduced move beat alpha: zero window again, at full depth
                if (score > alpha && reduction > 0)
                {
                    score = -Search(ref pos, newDepth, ply + 1, -alpha - 1, -alpha, ref childPv, true);
                }

                // Better than alpha and the window is wider (PV node): the exact score needs the full window
                if (score > alpha && score < beta)
                {
                    score = -Search(ref pos, newDepth, ply + 1, -beta, -alpha, ref childPv, true);
                }
            }

            pos.UnmakeMove(move, in undo);

            if (stop)
            {
                return 0;
            }

            if (score > bestScore)
            {
                bestScore = score;
                if (score > alpha)
                {
                    alpha = score;
                    bestMove = move;
                    SetPv(ref pv, move, in childPv);
                    if (score >= beta)
                    {
                        if (quiet)
                        {
                            history.UpdateQuiet(move, us, depth, ply, ref quietsTried, ref capturesTried,
                                                previous1, previous2);
                        }
                        else
                        if (move.IsCapture)
                        {
                            history.UpdateCapture(move, us, depth, ref capturesTried);
                        }

                        break;   // beta cutoff: the opponent will avoid this line
                    }
                }
            }

            if (quiet)
            {
                quietsTried.Add(move);
            }
            else
            if (move.IsCapture)
            {
                capturesTried.Add(move);
            }
        }

        if (legalMoves == 0)
        {
            return inCheck ? -Mate + ply : 0;   // checkmate (shorter mates score higher) or stalemate
        }

        // fail high: score is a lower bound; a move raised alpha: exact; none did: upper bound
        int bound = bestScore >= beta ? Bound.Lower
                  : bestMove != Move.None ? Bound.Exact
                  : Bound.Upper;
        int bestMoveKey = bestMove != Move.None ? bestMove.Key : 0;
        ttable.Store(pos.HashKey, bestMoveKey, ScoreToTT(bestScore, ply), depth, bound);

        return bestScore;
    }

    // Searches only noisy moves (captures, promotions) until the position is quiet,
    // so the evaluation is never taken in the middle of an exchange.
    // In check all moves are searched (no stand pat): a check must be answered.
    private int Quiescence(ref Pos pos, int ply, int alpha, int beta, ref PvPath pv)
    {
        pv.Clear();

        if (CheckStop())
        {
            return 0;
        }

        if (ply >= MaxPly - 1)
        {
            return Eval.Evaluate(in pos);
        }

        // Transposition table: any stored result of this position is deep enough here
        // (quiescence results are stored with depth 0, main search results deeper)
        bool ttHit = ttable.LookUp(pos.HashKey, out TTData tt);
        if (ttHit)
        {
            int ttScore = ScoreFromTT(tt.Score, ply);
            if (tt.Bound == Bound.Exact
                || (tt.Bound == Bound.Lower && ttScore >= beta)
                || (tt.Bound == Bound.Upper && ttScore <= alpha))
            {
                return ttScore;
            }
        }

        int originalAlpha = alpha;
        bool inCheck = pos.InCheck(pos.SideToMove);
        int bestScore;

        if (inCheck)
        {
            bestScore = -Infinity;
        }
        else
        {
            // Stand pat: the side to move may also decline all captures
            int standPat = Eval.Evaluate(in pos);
            if (standPat >= beta)
            {
                ttable.Store(pos.HashKey, 0, ScoreToTT(standPat, ply), QuiescenceDepth, Bound.Lower);
                return standPat;
            }

            if (standPat > alpha)
            {
                alpha = standPat;
            }

            bestScore = standPat;
        }

        // In check: all moves (a check must be answered); otherwise noisy moves only.
        // The TT move first (the picker gives it only if allowed: noisy, unless in check).
        Move ttMove = ttHit && tt.MoveKey != 0 ? MoveGen.MoveFromKey(in pos, tt.MoveKey) : Move.None;
        var picker = new MovePicker(ttMove, history, noisyOnly: !inCheck);
        Move bestMove = Move.None;
        int legalMoves = 0;
        var childPv = new PvPath();
        Move move;

        while ((move = picker.Next(in pos)) != Move.None)
        {
            // Not in check: a capture that loses material (SEE < 0) cannot raise the score above
            // stand pat. The picker gives these last, so all the remaining moves are bad too.
            if (!inCheck && picker.IsBadNoisy)
            {
                break;
            }

            if (!pos.MakeMove(move, out UnmakeInfo undo))
            {
                continue;   // illegal
            }

            legalMoves++;

            int score = -Quiescence(ref pos, ply + 1, -beta, -alpha, ref childPv);
            pos.UnmakeMove(move, in undo);

            if (stop)
            {
                return 0;
            }

            if (score > bestScore)
            {
                bestScore = score;
                if (score > alpha)
                {
                    alpha = score;
                    bestMove = move;
                    SetPv(ref pv, move, in childPv);
                    if (score >= beta)
                    {
                        break;
                    }
                }
            }
        }

        if (inCheck && legalMoves == 0)
        {
            bestScore = -Mate + ply;   // checkmate
        }

        // fail high: lower bound; above the original alpha (a move or stand pat): exact; else upper bound
        int bound = bestScore >= beta ? Bound.Lower
                  : bestScore > originalAlpha ? Bound.Exact
                  : Bound.Upper;
        int bestMoveKey = bestMove != Move.None ? bestMove.Key : 0;
        ttable.Store(pos.HashKey, bestMoveKey, ScoreToTT(bestScore, ply), QuiescenceDepth, bound);

        return bestScore;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ref SearchStackItem Item(int ply)
    {
        return ref searchStack[ply + SearchStackOffset];
    }

    // --- Move ordering (the order itself is in MovePicker, killers and history in History) ---

    // Move of the previous iteration's PV at this ply (checked by the picker before it is played)
    private Move PvMoveAt(int ply)
    {
        return ply < previousPv.Length ? previousPv[ply] : Move.None;
    }

    // --- PV ---

    // Best line from here = move + best line of the child it leads to
    private static void SetPv(ref PvPath pv, Move move, in PvPath childPv)
    {
        pv.Clear();
        pv.Append(move);
        pv.Append(in childPv);
    }

    // --- Transposition table scores ---

    // A mate score counts plies from the root; in the table it must count from the stored node,
    // because the same position can be reached at another ply.
    private static int ScoreToTT(int score, int ply)
    {
        if (score >= MateBound)
        {
            return score + ply;
        }

        if (score <= -MateBound)
        {
            return score - ply;
        }

        return score;
    }

    private static int ScoreFromTT(int score, int ply)
    {
        if (score >= MateBound)
        {
            return score - ply;
        }

        if (score <= -MateBound)
        {
            return score + ply;
        }

        return score;
    }

    // --- Time ---

    // The soft limit scaled by how sure the search is: a best move that keeps changing needs more time,
    // one that stayed the same for several iterations needs less; a falling score needs more.
    // Only with a clock (not with movetime or depth); never past the hard limit.
    private long AdjustedSoftLimit(int stableIterations, int scoreDrop)
    {
        if (!clockManaged)
        {
            return softLimitMs;
        }

        long percent = stableIterations == 0 ? UnstablePercent
                     : stableIterations >= StableIterations ? StablePercent
                     : 100;
        if (scoreDrop > ScoreDropMargin)
        {
            percent = percent * ScoreDropPercent / 100;
        }

        return Math.Min(softLimitMs * percent / 100, hardLimitMs);
    }

    private void SetTimeLimits(int side, in SearchLimits limits)
    {
        softLimitMs = long.MaxValue;
        hardLimitMs = long.MaxValue;
        clockManaged = false;

        if (limits.Infinite)
        {
            return;
        }

        if (limits.MoveTime > 0)
        {
            hardLimitMs = Math.Max(1, limits.MoveTime - MoveOverhead);
            softLimitMs = hardLimitMs;
            return;
        }

        if (!limits.HasClock)
        {
            return;   // no clock given (e.g. "go depth 6"): only the depth limits the search
        }

        // A clock at 0 or below (the GUI's clock ran out, or it is late): move at once, never search without a limit
        int time = Math.Max(side == Color.White ? limits.WhiteTime : limits.BlackTime, 1);
        int inc = side == Color.White ? limits.WhiteInc : limits.BlackInc;

        int movesToGo = limits.MovesToGo > 0 ? limits.MovesToGo : DefaultMovesToGo;
        long available = Math.Max(1, time - MoveOverhead);
        long target = time / movesToGo + inc * 3 / 4;   // time we would like to spend on this move

        hardLimitMs = Math.Max(1, Math.Min(target * 3, available * 3 / 4));
        // Each iteration takes about as long as all earlier ones together:
        // past half the target the next one would overshoot it.
        softLimitMs = Math.Min(target / 2, hardLimitMs);
        clockManaged = true;
    }

    // Counts the node and, every 2048 nodes, compares the clock with the hard limit.
    private bool CheckStop()
    {
        nodes++;
        if ((nodes & TimeCheckMask) == 0 && clock.ElapsedMilliseconds >= hardLimitMs)
        {
            stop = true;
        }

        if (nodes >= hardNodeLimit)
        {
            stop = true;
        }

        return stop;
    }

    // --- Helpers ---

    private static Move FirstLegalMove(ref Pos pos)
    {
        var moves = new MoveList();
        MoveGen.GenerateAll(in pos, ref moves);
        for (int i = 0; i < moves.Count; i++)
        {
            if (pos.IsLegal(moves[i]))
            {
                return moves[i];
            }
        }
        return Move.None;
    }

    // "info depth 7 score cp 35 nodes 123456 nps 2000000 time 61 pv e2e4 e7e5 ..."
    private void PrintInfo(int depth, int score)
    {
        long ms = clock.ElapsedMilliseconds;
        long nps = nodes * 1000 / Math.Max(ms, 1);

        output($"info depth {depth} score {ScoreToUci(score)} nodes {nodes} nps {nps} time {ms} pv {previousPv.ToUci()}");
    }

    // "cp 35", or "mate 3" (we mate in 3 moves) / "mate -2" (we are mated in 2 moves)
    private static string ScoreToUci(int score)
    {
        if (score >= MateBound)
        {
            return $"mate {(Mate - score + 1) / 2}";
        }

        if (score <= -MateBound)
        {
            return $"mate {-(Mate + score) / 2}";
        }

        return $"cp {score}";
    }
}
