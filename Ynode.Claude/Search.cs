using System.Diagnostics;
using System.Text;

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
}

// Iterative deepening + alpha-beta (negamax) + quiescence.
// One Searcher per engine; Think() runs on the search thread.
public sealed class Searcher
{
    public const int MaxPly = 128;
    public const int Infinity = 32001;
    public const int Mate = 32000;                  // score of "mated right now" is -Mate
    public const int MateBound = Mate - MaxPly;     // |score| >= MateBound means a forced mate

    private const int MoveOverhead = 30;            // ms kept back for GUI / OS delays
    private const int DefaultMovesToGo = 30;        // guess when the GUI gives no movestogo
    private const int TimeCheckMask = 2048 - 1;     // look at the clock every 2048 nodes

    // Move ordering scores
    private const int PvMoveScore = 1 << 20;        // move from the previous iteration's PV
    private const int NoisyScore = 1 << 16;         // captures and queen promotions before quiet moves

    private readonly Action<string> output;
    private readonly Stopwatch clock = new Stopwatch();

    // Triangular PV table: the best line found from 'ply' is stored at pvTable[ply * MaxPly ...]
    private readonly Move[] pvTable = new Move[MaxPly * MaxPly];
    private readonly int[] pvLength = new int[MaxPly];

    // PV of the last completed iteration: its moves are tried first in the next one
    private readonly Move[] previousPv = new Move[MaxPly];
    private int previousPvLength;

    private volatile bool stop;
    private long nodes;
    private long softLimitMs;   // do not start a new iteration after this
    private long hardLimitMs;   // abort the running iteration after this

    public Searcher(Action<string> output)
    {
        this.output = output;
    }

    // Set by Engine: true asks the running search to return as soon as possible
    public bool StopRequested
    {
        get { return stop; }
        set { stop = value; }
    }

    // Searches 'pos' within 'limits' and returns the best move (Move.None if there is no legal move).
    // 'pos' is changed during the search but is the same position again when Think returns.
    public Move Think(ref Pos pos, in SearchLimits limits)
    {
        clock.Restart();
        nodes = 0;
        previousPvLength = 0;
        SetTimeLimits(pos.SideToMove, in limits);

        // Fallback if even depth 1 is stopped: any legal move
        Move bestMove = FirstLegalMove(ref pos);
        if (bestMove == Move.None)
        {
            return Move.None;
        }

        int maxDepth = limits.Depth > 0 ? Math.Min(limits.Depth, MaxPly - 1) : MaxPly - 1;

        for (int depth = 1; depth <= maxDepth; depth++)
        {
            int score = Search(ref pos, depth, 0, -Infinity, Infinity);
            if (stop)
            {
                break;   // unfinished iteration: keep the result of the previous one
            }

            bestMove = pvTable[0];
            previousPvLength = pvLength[0];
            Array.Copy(pvTable, previousPv, previousPvLength);
            PrintInfo(depth, score);

            if (clock.ElapsedMilliseconds >= softLimitMs)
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

    // Alpha-beta in negamax form (fail-soft). Score is from the side to move's point of view.
    private int Search(ref Pos pos, int depth, int ply, int alpha, int beta)
    {
        pvLength[ply] = 0;

        bool inCheck = pos.InCheck(pos.SideToMove);
        if (inCheck)
        {
            depth++;   // check extension: never drop into quiescence while in check
        }

        if (depth <= 0)
        {
            return Quiescence(ref pos, ply, alpha, beta);
        }

        if (CheckStop())
        {
            return 0;
        }
        if (ply > 0 && pos.FiftyMoveCnt >= 100)
        {
            return 0;   // fifty-move rule (100 half moves)
        }
        if (ply >= MaxPly - 1)
        {
            return Eval.Evaluate(in pos);
        }

        var moves = new MoveList();
        MoveGen.GenerateAll(in pos, ref moves);
        Span<int> scores = stackalloc int[moves.Count];
        ScoreMoves(ref moves, scores, PvMoveAt(ply));

        int bestScore = -Infinity;
        int legalMoves = 0;

        for (int i = 0; i < moves.Count; i++)
        {
            PickNext(ref moves, scores, i);
            Move move = moves[i];

            pos.MakeMove(move, out UndoInfo undo);
            if (pos.InCheck(pos.SideToMove ^ 1))
            {
                pos.UnmakeMove(move, in undo);   // illegal: own king left in check
                continue;
            }
            legalMoves++;

            int score = -Search(ref pos, depth - 1, ply + 1, -beta, -alpha);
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
                    UpdatePv(ply, move);
                    if (score >= beta)
                    {
                        break;   // beta cutoff: the opponent will avoid this line
                    }
                }
            }
        }

        if (legalMoves == 0)
        {
            return inCheck ? -Mate + ply : 0;   // checkmate (shorter mates score higher) or stalemate
        }

        return bestScore;
    }

    // Searches only noisy moves (captures, promotions) until the position is quiet,
    // so the evaluation is never taken in the middle of an exchange.
    // In check all moves are searched (no stand pat): a check must be answered.
    private int Quiescence(ref Pos pos, int ply, int alpha, int beta)
    {
        pvLength[ply] = 0;

        if (CheckStop())
        {
            return 0;
        }
        if (ply >= MaxPly - 1)
        {
            return Eval.Evaluate(in pos);
        }

        bool inCheck = pos.InCheck(pos.SideToMove);
        int bestScore;
        var moves = new MoveList();

        if (inCheck)
        {
            bestScore = -Infinity;
            MoveGen.GenerateAll(in pos, ref moves);
        }
        else
        {
            // Stand pat: the side to move may also decline all captures
            int standPat = Eval.Evaluate(in pos);
            if (standPat >= beta)
            {
                return standPat;
            }
            if (standPat > alpha)
            {
                alpha = standPat;
            }
            bestScore = standPat;
            MoveGen.GenerateNoisy(in pos, ref moves);
        }

        Span<int> scores = stackalloc int[moves.Count];
        ScoreMoves(ref moves, scores, Move.None);
        int legalMoves = 0;

        for (int i = 0; i < moves.Count; i++)
        {
            PickNext(ref moves, scores, i);
            Move move = moves[i];

            pos.MakeMove(move, out UndoInfo undo);
            if (pos.InCheck(pos.SideToMove ^ 1))
            {
                pos.UnmakeMove(move, in undo);
                continue;
            }
            legalMoves++;

            int score = -Quiescence(ref pos, ply + 1, -beta, -alpha);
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
                    UpdatePv(ply, move);
                    if (score >= beta)
                    {
                        break;
                    }
                }
            }
        }

        if (inCheck && legalMoves == 0)
        {
            return -Mate + ply;   // checkmate
        }

        return bestScore;
    }

    // --- Move ordering ---

    // PV move first, then captures (most valuable victim, least valuable attacker), then the rest.
    private static void ScoreMoves(ref MoveList moves, scoped Span<int> scores, Move pvMove)
    {
        for (int i = 0; i < moves.Count; i++)
        {
            Move move = moves[i];
            int score = 0;

            if (move == pvMove)
            {
                score = PvMoveScore;
            }
            else
            {
                if (move.IsCapture)
                {
                    // victim * 8 - attacker: QxP < PxQ; piece indices Pawn = 0 .. Queen = 4
                    score += NoisyScore + (move.CapturedPiece + 1) * 8 - move.MovingPiece;
                }
                if (move.PromotionPiece == Piece.Queen)
                {
                    score += NoisyScore + 64;
                }
            }

            scores[i] = score;
        }
    }

    // Selection sort, one step: brings the best remaining move to 'index'.
    // Cheap because a cutoff usually comes after a few moves.
    private static void PickNext(ref MoveList moves, scoped Span<int> scores, int index)
    {
        int best = index;
        for (int i = index + 1; i < moves.Count; i++)
        {
            if (scores[i] > scores[best])
            {
                best = i;
            }
        }

        if (best != index)
        {
            moves.Swap(index, best);
            (scores[index], scores[best]) = (scores[best], scores[index]);
        }
    }

    private Move PvMoveAt(int ply)
    {
        return ply < previousPvLength ? previousPv[ply] : Move.None;
    }

    // --- PV ---

    // Best line from 'ply' = move + best line from 'ply + 1'
    private void UpdatePv(int ply, Move move)
    {
        int row = ply * MaxPly;
        int childRow = (ply + 1) * MaxPly;
        int childLength = ply + 1 < MaxPly ? pvLength[ply + 1] : 0;

        pvTable[row] = move;
        Array.Copy(pvTable, childRow, pvTable, row + 1, childLength);
        pvLength[ply] = childLength + 1;
    }

    // --- Time ---

    private void SetTimeLimits(int side, in SearchLimits limits)
    {
        softLimitMs = long.MaxValue;
        hardLimitMs = long.MaxValue;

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

        int time = side == Color.White ? limits.WhiteTime : limits.BlackTime;
        int inc = side == Color.White ? limits.WhiteInc : limits.BlackInc;
        if (time <= 0)
        {
            return;   // no clock given (e.g. "go depth 6"): only the depth limits the search
        }

        int movesToGo = limits.MovesToGo > 0 ? limits.MovesToGo : DefaultMovesToGo;
        long available = Math.Max(1, time - MoveOverhead);
        long target = time / movesToGo + inc * 3 / 4;   // time we would like to spend on this move

        hardLimitMs = Math.Min(target * 3, available * 3 / 4);
        // Each iteration takes about as long as all earlier ones together:
        // past half the target the next one would overshoot it.
        softLimitMs = Math.Min(target / 2, hardLimitMs);
    }

    // Counts the node and, every 2048 nodes, compares the clock with the hard limit.
    private bool CheckStop()
    {
        nodes++;
        if ((nodes & TimeCheckMask) == 0 && clock.ElapsedMilliseconds >= hardLimitMs)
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
            Move move = moves[i];
            pos.MakeMove(move, out UndoInfo undo);
            bool legal = !pos.InCheck(pos.SideToMove ^ 1);
            pos.UnmakeMove(move, in undo);
            if (legal)
            {
                return move;
            }
        }
        return Move.None;
    }

    // "info depth 7 score cp 35 nodes 123456 nps 2000000 time 61 pv e2e4 e7e5 ..."
    private void PrintInfo(int depth, int score)
    {
        long ms = clock.ElapsedMilliseconds;
        long nps = nodes * 1000 / Math.Max(ms, 1);

        var line = new StringBuilder();
        line.Append($"info depth {depth} score {ScoreToUci(score)} nodes {nodes} nps {nps} time {ms} pv");
        for (int i = 0; i < previousPvLength; i++)
        {
            line.Append(' ').Append(previousPv[i].ToUci());
        }
        output(line.ToString());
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
