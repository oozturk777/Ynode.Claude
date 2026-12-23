using System.Runtime.CompilerServices;

namespace Ynode.Claude;

// Staged move generation: moves are produced one at a time, best first, and generated only when needed.
// Most nodes cut off after the first move or two, so the quiet moves are often never generated.
//
//   1. TT move        no generation, only a pseudo-legality check
//   2. PV move        move of the previous iteration's PV at this ply, checked the same way
//   3. noisy moves    captures and promotions, by MVV-LVA
//   4. killer 1, 2    quiet moves that caused a cutoff at this ply in a sibling node, checked
//   5. quiet moves    by history score (not in quiescence, unless in check)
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
    private const int StageGenerateQuiet = 6;
    private const int StageQuiet = 7;
    private const int StageDone = 8;

    private MoveList moves;
    private InlineArray256<int> scores;
    private int index;
    private int stage;

    private readonly Move ttMove;
    private readonly Move pvMove;
    private readonly Move killer1;
    private readonly Move killer2;
    private readonly ReadOnlySpan<int> history;   // side to move's history, index from * 64 + to
    private readonly bool noisyOnly;              // quiescence when not in check

    // Quiescence: no PV move, no killers, no history
    public MovePicker(Move ttMove, bool noisyOnly)
        : this(ttMove, Move.None, Move.None, Move.None, default, noisyOnly)
    {
    }

    // 'ttMove' must already be checked (MoveGen.MoveFromKey does that); PV move and killers are checked here.
    public MovePicker(Move ttMove, Move pvMove, Move killer1, Move killer2, ReadOnlySpan<int> history, bool noisyOnly)
    {
        this.ttMove = ttMove;
        this.pvMove = pvMove;
        this.killer1 = killer1;
        this.killer2 = killer2;
        this.history = history;
        this.noisyOnly = noisyOnly;
        stage = StageTTMove;
    }

    // The next move, or Move.None when there are no more.
    // 'pos' must be the same position on every call (moves made in between are taken back).
    public Move Next(in Pos pos)
    {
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
                    ScoreNoisy();
                    index = 0;
                    stage = StageNoisy;
                    break;

                case StageNoisy:
                {
                    Move move = PickBest();
                    if (move != Move.None)
                    {
                        return move;
                    }

                    stage = noisyOnly ? StageDone : StageKiller1;
                    break;
                }

                case StageKiller1:
                    stage = StageKiller2;
                    if (IsNewKiller(in pos, killer1))
                    {
                        return killer1;
                    }

                    break;

                case StageKiller2:
                    stage = StageGenerateQuiet;
                    if (killer2 != killer1 && IsNewKiller(in pos, killer2))
                    {
                        return killer2;
                    }

                    break;

                case StageGenerateQuiet:
                    moves.Clear();
                    MoveGen.GenerateQuiet(in pos, ref moves);
                    ScoreQuiet();
                    index = 0;
                    stage = StageQuiet;
                    break;

                case StageQuiet:
                {
                    Move move = PickBest();
                    if (move != Move.None)
                    {
                        return move;
                    }

                    stage = StageDone;
                    break;
                }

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

    // A killer is played only if it is a quiet move here, was not given already, and is pseudo-legal.
    // (A killer is stored as a quiet move: if its target square is occupied now, IsPseudoLegal rejects it.)
    private readonly bool IsNewKiller(in Pos pos, Move killer)
    {
        return killer != Move.None
            && killer != ttMove
            && killer != pvMove
            && !killer.IsCapture && !killer.IsPromotion
            && MoveGen.IsPseudoLegal(in pos, killer);
    }

    // Captures: most valuable victim, least valuable attacker (victim * 8 - attacker: QxP < PxQ).
    // Queen promotions on top; under-promotions last.
    private void ScoreNoisy()
    {
        for (int i = 0; i < moves.Count; i++)
        {
            Move move = moves[i];
            int score = 0;
            if (move.IsCapture)
            {
                score += (move.CapturedPiece + 1) * 8 - move.MovingPiece;
            }

            if (move.PromotionPiece == Piece.Queen)
            {
                score += 64;
            }

            scores[i] = score;
        }
    }

    // Quiet moves: how often (and how deep) the same from-to move caused a cutoff before
    private void ScoreQuiet()
    {
        bool hasHistory = !history.IsEmpty;
        for (int i = 0; i < moves.Count; i++)
        {
            Move move = moves[i];
            scores[i] = hasHistory ? history[move.From * 64 + move.To] : 0;
        }
    }

    // Selection sort, one step: the best remaining move, skipping the moves already given
    // (TT, PV, killers: none of them can be in both the noisy and the quiet list).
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
            if (move != ttMove && move != pvMove && move != killer1 && move != killer2)
            {
                return move;
            }
        }
        return Move.None;
    }
}
