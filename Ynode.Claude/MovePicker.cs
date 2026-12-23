using System.Runtime.CompilerServices;

namespace Ynode.Claude;

// Staged move generation: moves are produced one at a time, best first, and generated only when needed.
// Most nodes cut off after the first move or two, so the quiet moves are often never generated.
//
//   1. TT move         no generation, only a pseudo-legality check
//   2. PV move         move of the previous iteration's PV at this ply, checked the same way
//   3. good noisy      captures and promotions whose SEE is >= 0: most valuable victim first, then capture history
//   4. killer 1, 2     quiet moves that caused a cutoff at this ply in a sibling node, checked
//   5. counter move    the quiet move that last refuted the opponent's previous move, checked
//   6. quiet moves     by history score: from-to + continuation (not in quiescence, unless in check)
//   7. bad noisy       the noisy moves that lose material (SEE < 0), kept back from stage 3
//
// A move given by an earlier stage is skipped when it comes again in a later one.
// Like the generator, the picker gives pseudo-legal moves: the caller still checks legality after MakeMove.
// A stack-only struct: create it as a local in the search, like MoveList.
public ref struct MovePicker
{
    private const int StageTTMove = 0;
    private const int StagePvMove = 1;
    private const int StageGenerateNoisy = 2;
    private const int StageNoisy = 3;
    private const int StageKiller1 = 4;
    private const int StageKiller2 = 5;
    private const int StageCounterMove = 6;
    private const int StageGenerateQuiet = 7;
    private const int StageQuiet = 8;
    private const int StageBadNoisy = 9;
    private const int StageDone = 10;

    // Captures: victim first, one VictimStep per piece value; capture history / 2 stays within
    // ±VictimStep / 2, so it only orders captures of the same victim.
    // Captures score at most (Piece.Queen + 1) * VictimStep + VictimStep / 2: a queen promotion goes above all of them.
    private const int VictimStep = CaptureHistory.Max;
    private const int QueenPromotionBonus = (Piece.Queen + 2) * VictimStep;

    // One list for all generated moves: the noisy moves first, the quiet moves appended after them.
    // The bad noisy moves are moved to the front (over moves already given), their SEE in 'scores'.
    private MoveList moves;
    private InlineArray256<int> scores;
    private int index;
    private int stage;
    private int badCount;

    // About the move returned last
    private int lastSee;
    private bool seeKnown;
    private bool isBadNoisy;

    private readonly Move ttMove;
    private readonly Move pvMove;
    private readonly Move killer1;
    private readonly Move killer2;
    private readonly Move counterMove;
    private readonly History history;              // quiet move scores
    private readonly Move previous1;               // the move one ply earlier (continuation history)
    private readonly Move previous2;               // the move two plies earlier
    private readonly bool noisyOnly;               // quiescence when not in check

    // Quiescence: no PV move, no killers, no counter move (quiet moves only come in check)
    public MovePicker(Move ttMove, History history, bool noisyOnly)
        : this(ttMove, Move.None, Move.None, Move.None, Move.None, history,
               Move.None, Move.None, noisyOnly)
    {
    }

    // 'ttMove' must already be checked (MoveGen.MoveFromKey does that); PV move, killers and counter move are checked here.
    public MovePicker(Move ttMove, Move pvMove, Move killer1, Move killer2, Move counterMove,
                      History history, Move previous1, Move previous2, bool noisyOnly)
    {
        this.ttMove = ttMove;
        this.pvMove = pvMove;
        this.killer1 = killer1;
        this.killer2 = killer2;
        this.counterMove = counterMove;
        this.history = history;
        this.previous1 = previous1;
        this.previous2 = previous2;
        this.noisyOnly = noisyOnly;
        stage = StageTTMove;
    }

    // True if the move returned last is a capture or promotion that loses material (SEE < 0)
    public readonly bool IsBadNoisy => isBadNoisy;

    // True if the SEE of the move returned last was computed here (noisy moves of stages 3 and 6,
    // except captures of a piece worth at least the capturer, which are known to be >= 0);
    // then LastSee holds it, and the search need not compute it again
    public readonly bool SeeKnown => seeKnown;

    public readonly int LastSee => lastSee;

    // The next move, or Move.None when there are no more.
    // 'pos' must be the same position on every call (moves made in between are taken back).
    public Move Next(in Pos pos)
    {
        seeKnown = false;
        isBadNoisy = false;

        while (true)
        {
            switch (stage)
            {
                case StageTTMove:
                    stage = StagePvMove;
                    if (ttMove != Move.None && Allowed(ttMove))
                    {
                        return ttMove;
                    }

                    break;

                case StagePvMove:
                    stage = StageGenerateNoisy;
                    if (pvMove != Move.None && pvMove != ttMove && Allowed(pvMove) && MoveGen.IsPseudoLegal(in pos, pvMove))
                    {
                        return pvMove;
                    }

                    break;

                case StageGenerateNoisy:
                    moves.Clear();
                    MoveGen.GenerateNoisy(in pos, ref moves);
                    ScoreNoisy(pos.SideToMove);
                    index = 0;
                    stage = StageNoisy;
                    break;

                case StageNoisy:
                {
                    Move move;
                    while ((move = PickBest()) != Move.None)
                    {
                        // Taking a piece worth at least the capturer can never lose material: no SEE needed
                        if (SEE.TakesEqualOrMore(move))
                        {
                            return move;
                        }

                        int see = SEE.Evaluate(in pos, move);
                        if (see >= 0)
                        {
                            lastSee = see;
                            seeKnown = true;
                            return move;
                        }

                        // Loses material: keep it for the end (its slot index - 1 is free to reuse)
                        moves.Swap(badCount, index - 1);
                        scores[badCount] = see;
                        badCount++;
                    }

                    stage = noisyOnly ? StageBadNoisy : StageKiller1;
                    index = 0;
                    break;
                }

                case StageKiller1:
                    stage = StageKiller2;
                    if (IsNewQuiet(in pos, killer1))
                    {
                        return killer1;
                    }

                    break;

                case StageKiller2:
                    stage = StageCounterMove;
                    if (killer2 != killer1 && IsNewQuiet(in pos, killer2))
                    {
                        return killer2;
                    }

                    break;

                case StageCounterMove:
                    stage = StageGenerateQuiet;
                    if (counterMove != killer1 && counterMove != killer2 && IsNewQuiet(in pos, counterMove))
                    {
                        return counterMove;
                    }

                    break;

                case StageGenerateQuiet:
                {
                    // Appended after the noisy moves: the bad noisy moves at the front stay
                    int quietStart = moves.Count;
                    MoveGen.GenerateQuiet(in pos, ref moves);
                    ScoreQuiet(quietStart, pos.SideToMove);
                    index = quietStart;
                    stage = StageQuiet;
                    break;
                }

                case StageQuiet:
                {
                    Move move = PickBest();
                    if (move != Move.None)
                    {
                        return move;
                    }

                    stage = StageBadNoisy;
                    index = 0;
                    break;
                }

                case StageBadNoisy:
                    // Already in victim / capture history order; TT and PV moves were skipped before they got here
                    if (index < badCount)
                    {
                        lastSee = scores[index];
                        seeKnown = true;
                        isBadNoisy = true;
                        return moves[index++];
                    }

                    stage = StageDone;
                    break;

                default:
                    return Move.None;
            }
        }
    }

    // In quiescence (not in check) only noisy moves may be given
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private readonly bool Allowed(Move move)
    {
        return !noisyOnly || move.IsCapture || move.IsPromotion;
    }

    // A killer or counter move is played only if it is a quiet move here, was not given already (TT, PV),
    // and is pseudo-legal. (Both are stored as quiet moves: if the target square is occupied now,
    // IsPseudoLegal rejects it.)
    private readonly bool IsNewQuiet(in Pos pos, Move move)
    {
        return move != Move.None
            && move != ttMove
            && move != pvMove
            && !move.IsCapture && !move.IsPromotion
            && MoveGen.IsPseudoLegal(in pos, move);
    }

    // Captures: most valuable victim first; among captures of the same victim, the one whose
    // capture history is best (how often the same piece taking on the same square cut before).
    // Queen promotions on top; under-promotions last.
    private void ScoreNoisy(int color)
    {
        for (int i = 0; i < moves.Count; i++)
        {
            Move move = moves[i];
            int score = 0;
            if (move.IsCapture)
            {
                score += (move.CapturedPiece + 1) * VictimStep + history.Capture.GetScore(color, move) / 2;
            }

            if (move.PromotionPiece == Piece.Queen)
            {
                score += QueenPromotionBonus;
            }

            scores[i] = score;
        }
    }

    // Quiet moves: how well the same from-to move, and the same move after the last two moves, cut before
    private void ScoreQuiet(int start, int color)
    {
        for (int i = start; i < moves.Count; i++)
        {
            scores[i] = history.QuietScore(color, moves[i], previous1, previous2);
        }
    }

    // Selection sort, one step: the best remaining move, skipping the moves already given
    // (TT, PV, killers, counter move: none of them can be in both the noisy and the quiet list).
    private Move PickBest()
    {
        while (index < moves.Count)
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

            Move move = moves[index++];
            if (move == ttMove || move == pvMove)
            {
                continue;
            }

            // Killers and the counter move were given only if quiet: a noisy move equal to one of them was not
            bool quiet = !move.IsCapture && !move.IsPromotion;
            if (quiet && (move == killer1 || move == killer2 || move == counterMove))
            {
                continue;
            }

            return move;
        }
        return Move.None;
    }
}
